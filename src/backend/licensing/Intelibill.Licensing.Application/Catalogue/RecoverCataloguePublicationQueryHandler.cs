using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The caller's own publication prepared under an operation key, and whether it was published.</summary>
public sealed class RecoverCataloguePublicationQueryHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    CataloguePublicationOperation operation)
{
    public Task<ErrorOr<CataloguePublicationView>> Handle(RecoverCataloguePublicationQuery query, CancellationToken token)
    {
        var (caller, key) = query;
        return drafts.InTransactionAsync<CataloguePublicationView>(async ct =>
        {
            if (await operation.AuthorizeAsync(caller, ct) is { } denied)
            {
                return denied;
            }

            var prepared = await store.ReadPreparationAsync(caller.AdminId, key, ct);
            if (prepared is null)
            {
                return Errors.Catalogue.OperationNotFound;
            }

            return await CataloguePublicationOperation.ReadViewAsync(store, prepared, ct);
        }, token);
    }
}
