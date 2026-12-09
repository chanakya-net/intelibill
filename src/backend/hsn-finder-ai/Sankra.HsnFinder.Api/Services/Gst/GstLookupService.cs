using System.Net;

namespace HsnFinder.Api.Services.Gst;

public sealed class GstLookupService(IGstRegistrationProvider provider, GstRegistrationCache cache)
{
    public async Task<GstLookupResult> LookupAsync(string gstin, GstLookupMode mode, CancellationToken cancellationToken)
    {
        if (mode == GstLookupMode.Default && cache.Find(gstin) is { } cached)
        {
            return new GstLookupResult(HttpStatusCode.OK, cached);
        }

        // Check again after waiting, so concurrent requests can share the first completed registration.
        var gate = cache.GetLookupGate(gstin);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (mode == GstLookupMode.Default && cache.Find(gstin) is { } completed)
            {
                return new GstLookupResult(HttpStatusCode.OK, completed);
            }

            if (mode == GstLookupMode.Refresh)
            {
                // A subsequent regular poll should observe the refresh already requested upstream.
                cache.Remove(gstin);
            }

            var lookup = await provider.LookupAsync(gstin, mode, cancellationToken);
            if (lookup.Status == HttpStatusCode.OK && lookup.Registration is { } registration)
            {
                cache.Store(registration);
            }

            return lookup;
        }
        finally
        {
            gate.Release();
        }
    }
}
