using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Licensing adds no Wolverine retry or error policy: a handler that throws runs once, and its exception reaches the
/// safe error middleware unchanged, so the answer is the one the same exception thrown by a Minimal API endpoint gets.
/// The real route's answers to a transient and a concurrency failure are pinned in the integration suite.
/// </summary>
public sealed partial class WolverineDispatchRunsOnceTests
{
    [Fact]
    public async Task A_failing_handler_runs_once_and_answers_as_the_same_exception_from_an_endpoint()
    {
        await using var host = await ProbeHosts.StartAsync(
            services: WolverineProbes.AddProbeMessaging,
            map: app => app.MapPost("/minimal/fail", IResult () =>
                throw new InvalidOperationException($"The store refused proof {WolverineProbes.Sentinel}.")));
        var client = host.GetTestClient();

        using var dispatched = await client.PostAsync(new Uri("/probe/fail", UriKind.Relative), null);
        using var direct = await client.PostAsync(new Uri("/minimal/fail", UriKind.Relative), null);

        Assert.Equal(1, host.Services.GetRequiredService<ProbeRecorder>().FailingCalls);
        Assert.Equal(HttpStatusCode.InternalServerError, dispatched.StatusCode);
        Assert.Equal(await DescribeAsync(direct), await DescribeAsync(dispatched));
    }

    /// <summary>
    /// The commonest runtime failure: the client leaves mid-read and the handler ends in
    /// <see cref="OperationCanceledException"/>. The pipeline finishes with the same status and the same warning-level
    /// log events (what licensing's sinks receive) as when a Minimal API endpoint's read is abandoned.
    /// </summary>
    [Fact]
    public async Task An_abandoned_read_ends_as_the_same_read_abandoned_in_an_endpoint()
    {
        using var logs = new CapturedEvents();
        await using var host = await ProbeHosts.StartAsync(
            services: services =>
            {
                WolverineProbes.AddProbeMessaging(services);
                services.AddSingleton<ILoggerProvider>(logs);
                services.AddTransient<IStartupFilter, FinishedStatus>();
            },
            map: app => app.MapGet("/minimal/abandoned", async (Guid id, ProbeRecorder recorder, HttpContext context) =>
            {
                recorder.For(id).Started.TrySetResult(context.RequestAborted.CanBeCanceled);
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
                return Results.Ok();
            }));

        var direct = await AbandonAsync(host, logs, "/minimal/abandoned");
        var dispatched = await AbandonAsync(host, logs, "/probe/abandoned");

        Assert.Equal(direct, dispatched);
    }

    private static async Task<string> AbandonAsync(WebApplication host, CapturedEvents logs, string path)
    {
        var id = Guid.NewGuid();
        var gate = host.Services.GetRequiredService<ProbeRecorder>().For(id);
        var before = logs.Count;
        using var leave = new CancellationTokenSource();
        _ = host.GetTestClient().GetAsync(new Uri($"{path}?id={id}", UriKind.Relative), leave.Token);
        Assert.True(await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await leave.CancelAsync();
        var status = await gate.Finished.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        return $"{status} {logs.Since(before)}";
    }

    /// <summary>Records the status each probe request finished with, outside every other middleware.</summary>
    private sealed class FinishedStatus(ProbeRecorder recorder) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, inner) =>
            {
                try
                {
                    await inner(context);
                }
                finally
                {
                    if (Guid.TryParse(context.Request.Query["id"], out var id))
                    {
                        recorder.For(id).Finished.TrySetResult(context.Response.StatusCode);
                    }
                }
            });
            next(app);
        };
    }

    /// <summary>
    /// Warning-level and worse events, what the licensing sinks keep. <see cref="LogLevel.None"/> (Wolverine's failure
    /// log level here) is never written, as every built-in provider and Serilog's treat it.
    /// </summary>
    private sealed class CapturedEvents : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _events = new();

        internal int Count => _events.Count;

        internal string Since(int before) => string.Join(" | ", _events.Skip(before));

        public ILogger CreateLogger(string categoryName) => new Category(categoryName, _events);

        public void Dispose()
        {
        }

        private sealed class Category(string name, ConcurrentQueue<string> events) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and < LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    events.Enqueue($"{name} {logLevel} {eventId.Name} {exception?.GetType().Name}");
                }
            }
        }
    }

    private static async Task<string> DescribeAsync(HttpResponseMessage response) =>
        $"{(int)response.StatusCode} {response.Content.Headers.ContentType} {response.Headers.CacheControl} "
        + TraceId().Replace(await response.Content.ReadAsStringAsync(), "\"traceId\":\"{traceId}\"");

    [GeneratedRegex("\"traceId\":\"[^\"]*\"")]
    private static partial Regex TraceId();
}
