using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads the recorded outcome of an ownership transfer acceptance by its operation key.</summary>
public sealed class RecoverBillingOwnershipAcceptanceQueryHandler(
    IBillingDelegationAccess access,
    IBillingOwnershipTransferStore store)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<BillingOwnershipOutcomeV1>> Handle(RecoverBillingOwnershipAcceptanceQuery message, CancellationToken ct) =>
        access.ExecuteAsync(message.Proof, (_, token) => store.RecoverAcceptAsync(message.Key, token), ct);
#pragma warning restore CA1062
}
