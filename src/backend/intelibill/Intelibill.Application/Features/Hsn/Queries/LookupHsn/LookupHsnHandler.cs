using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Hsn.Queries.LookupHsn;

public sealed class LookupHsnHandler(
    IHsnCacheRepository hsnCacheRepository,
    IExternalHsnLookupService externalHsnLookupService,
    IUnitOfWork unitOfWork)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<LookupHsnResult>> HandleAsync(LookupHsnQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.ProductName))
        {
            return Errors.Hsn.EmptyProductName;
        }

        var normalizedName = query.ProductName.Trim();

        if (normalizedName.Length > HsnCache.MaxProductNameLength)
        {
            return Errors.Hsn.ProductNameTooLong;
        }

        var cached = await hsnCacheRepository.GetByProductNameAsync(normalizedName, cancellationToken);
        if (cached is not null)
        {
            return Map(cached.Suggestions);
        }

        var external = await externalHsnLookupService.LookupAsync(normalizedName, cancellationToken);
        if (external.IsError)
        {
            return external.Errors;
        }

        if (!external.Value.Success || external.Value.Data is null)
        {
            return Errors.Hsn.LookupFailed;
        }

        var suggestions = ExternalHsnSuggestionReader.Read(external.Value.Data);

        // An empty answer is not cached: this table never expires, and the finder also answers with an empty
        // list when the model's reply could not be read.
        if (suggestions.Count > 0)
        {
            await hsnCacheRepository.SaveAsync(HsnCache.Create(normalizedName, suggestions), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Map(suggestions);
    }
#pragma warning restore CA1062

    private static LookupHsnResult Map(IReadOnlyList<HsnSuggestion> suggestions)
    {
        return new LookupHsnResult(
            suggestions
                .Select(suggestion => new HsnSuggestionResult(suggestion.HsnCode, suggestion.GstRate))
                .ToArray());
    }
}
