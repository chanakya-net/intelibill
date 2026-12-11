using System.Diagnostics;
using OpenTelemetry;

namespace Intelibill.Shared.Web.Observability;

/// <summary>
/// Removes SQL text and exception details before spans are exported. EF Core instrumentation sets a
/// failed command's status description to the provider's message, which can quote the value a
/// customer typed; Wolverine does the same for a failed handler. The span keeps its error status
/// and exception type, so a failure is still found and classified — by its trace id, against the
/// safe diagnostic in the logs.
/// </summary>
/// <remarks>
/// Span events cannot be edited after they are added. ASP.NET Core and HttpClient instrumentation
/// only add exception events when <c>RecordException</c> is on, and it is not.
/// </remarks>
public sealed class SafeSpanProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Status == ActivityStatusCode.Error && data.StatusDescription is not null)
        {
            data.SetStatus(ActivityStatusCode.Error);
        }

        data.SetTag("db.statement", null);
        data.SetTag("db.query.text", null);
        // Instrumentation can opt into recording bound values with a tag per parameter.
        var parameterNames = data.TagObjects
            .Where(tag => tag.Key.StartsWith("db.query.parameter.", StringComparison.Ordinal))
            .Select(tag => tag.Key)
            .ToArray();
        foreach (var name in parameterNames)
        {
            data.SetTag(name, null);
        }

        data.SetTag("exception.message", null);
        data.SetTag("exception.stacktrace", null);
    }
}
