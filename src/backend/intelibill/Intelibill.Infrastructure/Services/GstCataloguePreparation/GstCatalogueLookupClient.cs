using System.Globalization;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

/// <summary>
/// Bounded external lookup collaborator for GST catalogue scan enrichment.
/// Calls barcode metadata with API-key-only auth (null Authorization header) and goods HSN finder.
/// </summary>
internal sealed class GstCatalogueLookupClient(
    IExternalProductLookupService productLookup,
    IExternalHsnLookupService hsnLookup,
    IHsnCacheRepository hsnCache)
{
    public async Task<(ExternalProductLookupResult? Result, bool Failed)> LookupBarcodeAsync(
        string? barcode,
        Dictionary<string, (ExternalProductLookupResult? Result, bool Failed)> cache,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return (null, false);
        }

        var key = barcode.Trim();
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var response = await productLookup.LookupByBarcodeAsync(key, authorizationHeader: null, ct);
        var entry = response.IsError ? ((ExternalProductLookupResult?)null, true) : (response.Value, false);
        cache[key] = entry;
        return entry;
    }

    public async Task<(IReadOnlyList<ExternalHsnSuggestion>? Results, bool Failed)> LookupHsnAsync(
        string productName,
        Dictionary<string, (IReadOnlyList<ExternalHsnSuggestion>? Results, bool Failed)> cache,
        CancellationToken ct)
    {
        var key = productName.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            return ([], false);
        }

        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var cachedEntry = await hsnCache.GetByProductNameAsync(key, ct);
        if (cachedEntry is { Suggestions.Count: > 0 })
        {
            IReadOnlyList<ExternalHsnSuggestion> mapped = cachedEntry.Suggestions
                .Select(c => new ExternalHsnSuggestion(c.HsnCode, c.GstRate.ToString("0.##", CultureInfo.InvariantCulture)))
                .ToList();
            cache[key] = (mapped, false);
            return (mapped, false);
        }

        var external = await hsnLookup.LookupAsync(key, ct);
        if (external.IsError)
        {
            cache[key] = (null, true);
            return (null, true);
        }

        IReadOnlyList<ExternalHsnSuggestion> suggestions = external.Value.Data ?? [];
        cache[key] = (suggestions, false);
        return (suggestions, false);
    }
}
