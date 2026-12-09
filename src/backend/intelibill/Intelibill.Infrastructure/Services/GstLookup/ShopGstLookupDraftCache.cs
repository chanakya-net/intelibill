using Intelibill.Application.Features.Shops.GstLookup;
using Microsoft.Extensions.Caching.Memory;

namespace Intelibill.Infrastructure.Services.GstLookup;

internal sealed class ShopGstLookupDraftCache : IShopGstLookupDrafts, IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });

    public bool TryStore(Guid lookupId, ShopGstLookupDraft draft)
    {
        cache.Set(lookupId, draft, new MemoryCacheEntryOptions
        {
            // Account for both the UTF-16 response and the fixed metadata of each entry.
            Size = draft.ResponseJson.Length * sizeof(char) + 256,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(20)
        });

        return cache.TryGetValue(lookupId, out _);
    }

    public ShopGstLookupDraft? Find(Guid lookupId, Guid userId, Guid sessionId)
    {
        return cache.TryGetValue(lookupId, out ShopGstLookupDraft? draft)
            && draft is not null
            && draft.UserId == userId
            && draft.SessionId == sessionId
            ? draft
            : null;
    }

    public void Remove(Guid lookupId) => cache.Remove(lookupId);

    public void Dispose() => cache.Dispose();
}
