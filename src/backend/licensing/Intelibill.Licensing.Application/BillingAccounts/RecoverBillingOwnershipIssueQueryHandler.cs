using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads the recorded outcome of an ownership transfer issue by its operation key.</summary>
public sealed class RecoverBillingOwnershipIssueQueryHandler(IBillingDelegationAccess access, IBillingOwnershipTransferStore store)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<BillingOwnershipAcknowledgementV1>> Handle(RecoverBillingOwnershipIssueQuery message,
        CancellationToken ct) => access.ExecuteAsync(message.Proof, (_, token) => store.RecoverIssueAsync(message.Key, token), ct);
#pragma warning restore CA1062
}
