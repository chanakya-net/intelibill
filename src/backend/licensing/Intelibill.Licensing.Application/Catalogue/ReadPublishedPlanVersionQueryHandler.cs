using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Reads one published plan version under the verified actor-scoped delegation.</summary>
public sealed class ReadPublishedPlanVersionQueryHandler(
    IBillingDelegationAccess access,
    IPublishedCatalogueReader reader,
    ICataloguePublicationApproval approval)
{
    public async Task<ErrorOr<PublishedPlanVersionV1>> Handle(ReadPublishedPlanVersionQuery message, CancellationToken token)
    {
        var (delegation, versionId) = message;
        if (delegation is not { Action: PublishedCatalogueV1.Read, AccountId: null }
            || delegation.Path != PublishedCatalogueV1.VersionPath(versionId) || versionId == Guid.Empty)
        {
            return Errors.Billing.DelegationInvalid;
        }

        var filter = approval.HistoricalFixtureFilter;
        var result = await access.ExecuteAsync<PublishedPlanVersionV1?>(delegation, async (_, ct) =>
            await reader.ReadVersionAsync(delegation.ReplayId, versionId, filter, approval.PublicFixtureFilter == filter, ct),
            token);
        if (result.IsError)
        {
            return result.Errors;
        }

        return result.Value is { } version ? version : Errors.Billing.PlanVersionNotFound;
    }
}
