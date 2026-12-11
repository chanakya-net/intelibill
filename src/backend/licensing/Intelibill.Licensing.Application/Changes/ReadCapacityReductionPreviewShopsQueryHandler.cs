using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>One page of the shops a reduction preview froze, bound to its account, term and preview.</summary>
public sealed class ReadCapacityReductionPreviewShopsQueryHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store)
{
    public Task<ErrorOr<CapacityReductionShopPageV1>> Handle(ReadCapacityReductionPreviewShopsQuery message, CancellationToken ct)
    {
        var (proof, account, term, preview, after) = message;
        return access.ExecuteAsync<CapacityReductionShopPageV1>(proof, async (_, token) =>
            await store.PreviewShopsPageAsync(account, term, preview, after, token) is { } page
                ? page : Errors.Billing.CapacityReductionNotFound, ct);
    }
}
