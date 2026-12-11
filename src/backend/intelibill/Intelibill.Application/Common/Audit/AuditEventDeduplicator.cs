using System.Text.Json;

namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Deduplicates NDJSON audit lines by event <c>id</c>, preserving first-seen order.
/// Used by readers because at-least-once Blob appends can record the same event twice after a crash.
/// </summary>
public sealed class AuditEventDeduplicator
{
    private readonly HashSet<Guid> _seenIds = [];

    public bool TryMarkSeen(Guid eventId) => _seenIds.Add(eventId);

#pragma warning disable CA1062 // An explicit null guard on lines would change exception behavior.
    public IReadOnlyList<string> DeduplicateLines(IEnumerable<string> lines)
    {
        var results = new List<string>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (TryReadEventId(line, out var eventId) && !_seenIds.Add(eventId))
            {
                continue;
            }

            results.Add(line);
        }

        return results;
    }
#pragma warning restore CA1062

    public static bool TryReadEventId(string ndjsonLine, out Guid eventId)
    {
        eventId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(ndjsonLine))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(ndjsonLine);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("id", out var idElement)
                && idElement.ValueKind == JsonValueKind.String
                && Guid.TryParse(idElement.GetString(), out eventId))
            {
                return true;
            }
        }
        catch (JsonException)
        {
            // Malformed line cannot be deduplicated by id; caller decides whether to keep or skip.
        }

        return false;
    }
}
