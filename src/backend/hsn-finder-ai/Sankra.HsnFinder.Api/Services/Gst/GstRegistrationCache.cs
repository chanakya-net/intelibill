using System.Text.Json;
using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services.Gst;

public sealed class GstRegistrationCache(TimeProvider clock) : IDisposable
{
    private const int MaxEntries = 100;
    private const int MaxPayloadBytes = 32 * 1024 * 1024;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Lock sync = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> entries = [with(StringComparer.Ordinal)];
    private readonly LinkedList<Entry> recency = new();
    private readonly SemaphoreSlim[] lookupGates =
        Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private int payloadBytes;

    public GstRegistration? Find(string gstin)
    {
        var payload = FindPayload(gstin);
        return payload is null ? null : JsonSerializer.Deserialize<GstRegistration>(payload, JsonOptions);
    }

#pragma warning disable CA1062 // An explicit null guard on registration would change exception behavior.
    public void Store(GstRegistration registration)
    {
        // Serialized UTF-8 makes the retained payload size measurable, including filing history.
        var payload = JsonSerializer.SerializeToUtf8Bytes(registration, JsonOptions);
        if (payload.Length > MaxPayloadBytes)
        {
            return;
        }

        lock (sync)
        {
            if (entries.TryGetValue(registration.Gstin, out var previous))
            {
                RemoveEntry(previous);
            }

            var now = clock.GetUtcNow();
            if (WouldExceedCapacity(payload.Length))
            {
                RemoveExpiredEntries(now);
            }

            while (WouldExceedCapacity(payload.Length))
            {
                RemoveEntry(recency.Last!);
            }

            var entry = new Entry(registration.Gstin, payload, now + Lifetime);
            entries.Add(registration.Gstin, recency.AddFirst(entry));
            payloadBytes += payload.Length;
        }
    }
#pragma warning restore CA1062

    public void Remove(string gstin)
    {
        lock (sync)
        {
            if (entries.TryGetValue(gstin, out var entry))
            {
                RemoveEntry(entry);
            }
        }
    }

    internal SemaphoreSlim GetLookupGate(string gstin) =>
        lookupGates[(uint)StringComparer.Ordinal.GetHashCode(gstin) % lookupGates.Length];

    public void Dispose()
    {
        foreach (var gate in lookupGates)
        {
            gate.Dispose();
        }
    }

    private byte[]? FindPayload(string gstin)
    {
        lock (sync)
        {
            if (!entries.TryGetValue(gstin, out var entry))
            {
                return null;
            }

            if (entry.Value.ExpiresAt <= clock.GetUtcNow())
            {
                RemoveEntry(entry);
                return null;
            }

            recency.Remove(entry);
            recency.AddFirst(entry);
            return entry.Value.Payload;
        }
    }

    private bool WouldExceedCapacity(int newPayloadBytes) =>
        entries.Count >= MaxEntries || payloadBytes + newPayloadBytes > MaxPayloadBytes;

    private void RemoveExpiredEntries(DateTimeOffset now)
    {
        var entry = recency.First;
        while (entry is not null)
        {
            var next = entry.Next;
            if (entry.Value.ExpiresAt <= now)
            {
                RemoveEntry(entry);
            }

            entry = next;
        }
    }

    private void RemoveEntry(LinkedListNode<Entry> entry)
    {
        recency.Remove(entry);
        entries.Remove(entry.Value.Gstin);
        payloadBytes -= entry.Value.Payload.Length;
    }

    private sealed record Entry(string Gstin, byte[] Payload, DateTimeOffset ExpiresAt);
}
