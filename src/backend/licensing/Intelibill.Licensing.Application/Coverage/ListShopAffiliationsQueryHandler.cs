using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Lists the account's shop affiliation requests under the verified delegation.</summary>
public sealed class ListShopAffiliationsQueryHandler(IBillingDelegationAccess access, IShopAffiliationStore store)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<AccountAffiliationsV1>> Handle(ListShopAffiliationsQuery message, CancellationToken ct) =>
        access.ExecuteAsync<AccountAffiliationsV1>(message.Proof, (_, token) => store.ListAsync(message.Account, token), ct);
#pragma warning restore CA1062
}
