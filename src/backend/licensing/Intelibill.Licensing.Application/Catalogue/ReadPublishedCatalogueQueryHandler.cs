using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Reads one page of the plans published to merchants under the verified actor-scoped delegation.</summary>
public sealed class ReadPublishedCatalogueQueryHandler(
    IBillingDelegationAccess access,
    IPublishedCatalogueReader reader,
    ICataloguePublicationApproval approval)
{
    public Task<ErrorOr<PublishedCatalogueV1>> Handle(ReadPublishedCatalogueQuery message, CancellationToken token)
    {
        var (delegation, after) = message;
        if (delegation is not { Action: PublishedCatalogueV1.Read, AccountId: null }
            || delegation.Path != PublishedCatalogueV1.ReadPath(after) || after == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<PublishedCatalogueV1>>(Errors.Billing.DelegationInvalid);
        }

        return access.ExecuteAsync<PublishedCatalogueV1>(delegation, async (_, ct) =>
        {
            if (approval.PublicFixtureFilter is not { } filter)
            {
                return new PublishedCatalogueV1([], null);
            }

            var rows = await reader.ListAsync(delegation.ReplayId, after, PublishedCatalogueV1.PageSize + 1, filter, ct);
            var items = rows.Take(PublishedCatalogueV1.PageSize).ToArray();
            return new PublishedCatalogueV1(items, rows.Count > items.Length ? items[^1].PlanId : null);
        }, token);
    }
}
