using Intelibill.Application.Features.Shops.GstLookup;

namespace Intelibill.Infrastructure.Services.GstLookup;

internal sealed class ShopGstLookupDraftCache(TimeProvider clock) : IShopGstLookupDrafts
{
    private const long MaxPayloadBytes = 32L * 1024 * 1024;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);

    private readonly Lock sync = new();
    private readonly Dictionary<Guid, LinkedListNode<Entry>> entries = [];
    private readonly LinkedList<Entry> recency = new();
    private long payloadBytes;

    public bool TryStore(Guid lookupId, ShopGstLookupDraft draft)
    {
        // Account for both the UTF-16 response and the fixed metadata of each entry.
        var size = draft.ResponseJson.Length * (long)sizeof(char) + 256;
        if (size > MaxPayloadBytes)
        {
            return false;
        }

        lock (sync)
        {
            if (entries.TryGetValue(lookupId, out var existing))
            {
                RemoveEntry(existing);
            }

            var now = clock.GetUtcNow();
            if (payloadBytes + size > MaxPayloadBytes)
            {
                RemoveExpiredEntries(now);
            }

            while (payloadBytes + size > MaxPayloadBytes)
            {
                RemoveEntry(recency.Last!);
            }

            var entry = new Entry(lookupId, draft, size, now + Lifetime);
            entries.Add(lookupId, recency.AddFirst(entry));
            payloadBytes += size;
            return true;
        }
    }

    public ShopGstLookupDraft? Find(Guid lookupId, Guid userId, Guid sessionId)
    {
        lock (sync)
        {
            if (!entries.TryGetValue(lookupId, out var node))
            {
                return null;
            }

            if (node.Value.ExpiresAt <= clock.GetUtcNow())
            {
                RemoveEntry(node);
                return null;
            }

            if (node.Value.Draft.UserId != userId || node.Value.Draft.SessionId != sessionId)
            {
                return null;
            }

            recency.Remove(node);
            recency.AddFirst(node);
            return node.Value.Draft;
        }
    }

    public void Remove(Guid lookupId)
    {
        lock (sync)
        {
            if (entries.TryGetValue(lookupId, out var node))
            {
                RemoveEntry(node);
            }
        }
    }

    private void RemoveExpiredEntries(DateTimeOffset now)
    {
        var current = recency.First;
        while (current is not null)
        {
            var next = current.Next;
            if (current.Value.ExpiresAt <= now)
            {
                RemoveEntry(current);
            }

            current = next;
        }
    }

    private void RemoveEntry(LinkedListNode<Entry> node)
    {
        recency.Remove(node);
        entries.Remove(node.Value.LookupId);
        payloadBytes -= node.Value.Size;
    }

    private sealed record Entry(Guid LookupId, ShopGstLookupDraft Draft, long Size, DateTimeOffset ExpiresAt);
}
