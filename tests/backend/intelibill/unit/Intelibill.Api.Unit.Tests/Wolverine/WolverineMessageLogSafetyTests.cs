using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Intelibill.Api.Unit.Tests.Wolverine;

/// <summary>
/// A dispatched message can carry signed proofs and caller data, and a record prints every member. Whether its
/// handler succeeds or fails, the secret reaches neither a merchant log sink (Wolverine's own failure log nor the
/// safe error middleware's) nor a span the exporter sees, nor any activity a listener on every source sees.
/// </summary>
public sealed class WolverineMessageLogSafetyTests : IAsyncLifetime
{
    private readonly CapturingSink _sink = new();
    private readonly CapturingSpans _exported = new();
    private readonly ConcurrentQueue<(string TraceId, string Text)> _anySource = new();
    private ActivityListener? _listener;
    private WebApplication _host = null!; // Set in InitializeAsync, before any test runs.

    public async ValueTask InitializeAsync()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _anySource.Enqueue((activity.TraceId.ToHexString(), CapturingSpans.Describe(activity))),
        };
        ActivitySource.AddActivityListener(_listener);
        _host = await MessageLogSafetyProbes.StartAsync(services =>
        {
            services.AddSingleton<ILogEventSink>(_sink);
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.SetSampler(new AlwaysOnSampler()).AddProcessor(_exported));
        });
    }

    public async ValueTask DisposeAsync()
    {
        _listener?.Dispose();
        await _host.DisposeAsync();
        _exported.Dispose();
    }

    [Fact]
    public async Task A_failed_handler_leaks_no_message_member_to_logs_or_spans()
    {
        using var response = await _host.GetTestClient().PostAsync(new Uri("/probe/fail", UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, body, StringComparison.Ordinal);
        // Other tests' hosts run in this process too; their spans share the ASP.NET Core activity source.
        var traceId = JsonElement.Parse(body).GetProperty("traceId").GetString()!;
        await _sink.WaitForAsync(logEvent => logEvent.Properties.ContainsKey("ExceptionTypes"));
        Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, _sink.Rendered(), StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", _sink.Rendered(), StringComparison.Ordinal);
        var exported = await _exported.WaitForServerSpanAsync(traceId);
        Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, exported, StringComparison.Ordinal);
        var activities = _anySource.Where(activity => activity.TraceId == traceId).Select(activity => activity.Text).ToArray();
        Assert.NotEmpty(activities);
        Assert.All(activities, activity => Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, activity, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_successful_handler_leaks_no_message_member_to_logs_or_spans()
    {
        using var response = await _host.GetTestClient().PostAsync(new Uri("/probe/echo", UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"\"{MessageLogSafetyProbes.Sentinel.Length}\"", await response.Content.ReadAsStringAsync());
        var traceId = await TraceOfAsync("probe/echo");
        Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, _sink.Rendered(), StringComparison.Ordinal);
        var exported = await _exported.WaitForServerSpanAsync(traceId);
        Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, exported, StringComparison.Ordinal);
        var activities = _anySource.Where(activity => activity.TraceId == traceId).Select(activity => activity.Text).ToArray();
        Assert.True(activities.Length > 1, "The dispatch recorded no activity of its own under the request.");
        Assert.All(activities, activity => Assert.DoesNotContain(MessageLogSafetyProbes.Sentinel, activity, StringComparison.Ordinal));
    }

    /// <summary>The trace of the request whose server activity names the route (a success body holds no trace id).</summary>
    private async Task<string> TraceOfAsync(string route)
    {
        string? Find() => _anySource.FirstOrDefault(activity => activity.Text.Contains(route, StringComparison.Ordinal)).TraceId;
        for (var attempt = 0; attempt < 50 && Find() is null; attempt++)
        {
            await Task.Delay(100);
        }

        return Find() ?? throw new InvalidOperationException($"No activity named {route}.");
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();

        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

        public async Task WaitForAsync(Func<LogEvent, bool> predicate)
        {
            for (var attempt = 0; attempt < 50 && !_events.Any(predicate); attempt++)
            {
                await Task.Delay(100);
            }

            Assert.Contains(_events, logEvent => predicate(logEvent));
        }

        /// <summary>Every event as the deployed console sink writes it, then with its message rendered.</summary>
        public string Rendered()
        {
            using var writer = new StringWriter();
            foreach (var logEvent in _events)
            {
                new CompactJsonFormatter().Format(logEvent, writer);
                new RenderedCompactJsonFormatter().Format(logEvent, writer);
                writer.Write(logEvent.Exception?.ToString());
            }

            return writer.ToString();
        }
    }

    /// <summary>Registered after the merchant processors, so it sees each span where an exporter would.</summary>
    private sealed class CapturingSpans : BaseProcessor<Activity>
    {
        private readonly ConcurrentQueue<(string TraceId, ActivityKind Kind, string Text)> _spans = new();

        public override void OnEnd(Activity data)
        {
            ArgumentNullException.ThrowIfNull(data);
            _spans.Enqueue((data.TraceId.ToHexString(), data.Kind, Describe(data)));
        }

        /// <summary>Every exported span of the trace, once its server span has ended.</summary>
        public async Task<string> WaitForServerSpanAsync(string traceId)
        {
            bool Ended() => _spans.Any(span => span.TraceId == traceId && span.Kind == ActivityKind.Server);
            for (var attempt = 0; attempt < 50 && !Ended(); attempt++)
            {
                await Task.Delay(100);
            }

            Assert.True(Ended(), $"No server span for trace {traceId} reached the exporter position.");
            return string.Join('\n', _spans.Where(span => span.TraceId == traceId).Select(span => span.Text));
        }

        /// <summary>The status, every tag, and every event with its tags (where an exception's text would be).</summary>
        internal static string Describe(Activity activity) => string.Join('\n',
            [
                activity.DisplayName,
                activity.StatusDescription ?? string.Empty,
                .. activity.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"),
                .. activity.Events.SelectMany(activityEvent => activityEvent.Tags
                    .Select(tag => $"{activityEvent.Name}:{tag.Key}={tag.Value}")),
            ]);
    }
}
