using System.Collections.Concurrent;
using System.Diagnostics;
using OpenTelemetry;

namespace Intelibill.Tests.Observability;

/// <summary>Registered after the licensing processors, so it sees each span where an exporter would.</summary>
internal sealed class CapturingSpans : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<(string TraceId, ActivityKind Kind, string Text)> _spans = new();

    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _spans.Enqueue((data.TraceId.ToHexString(), data.Kind, Describe(data)));
    }

    public async Task<(ActivityKind Kind, string Text)[]> TraceAsync(string traceId, string? serverRoute = null)
    {
        bool Ended() => _spans.Any(span => span.TraceId == traceId && span.Kind == ActivityKind.Server
            && (serverRoute is null || span.Text.Contains(serverRoute, StringComparison.Ordinal)));
        for (var attempt = 0; attempt < 50 && !Ended(); attempt++)
        {
            await Task.Delay(100);
        }

        Assert.True(Ended(), $"No server span for trace {traceId} reached the exporter position.");
        return [.. _spans.Where(span => span.TraceId == traceId).Select(span => (span.Kind, span.Text))];
    }

    public async Task<string> WaitForServerSpanAsync(string traceId) =>
        string.Join('\n', (await TraceAsync(traceId)).Select(span => span.Text));

    /// <summary>The status, every tag, and every event with its tags (where an exception's text would be).</summary>
    internal static string Describe(Activity activity) => string.Join('\n',
        [
            $"{activity.Source.Name} {activity.Kind} {activity.DisplayName} {activity.Status} {activity.StatusDescription}",
            .. activity.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"),
            .. activity.Events.SelectMany(activityEvent => activityEvent.Tags
                .Select(tag => $"{activityEvent.Name}:{tag.Key}={tag.Value}")),
        ]);
}
