using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads the recorded outcome of an ownership transfer issue by its operation key.</summary>
public sealed class RecoverBillingOwnershipIssueQueryHandler(IBillingDelegationAccess access, IBillingOwnershipTransferStore store)
{
    public Task<ErrorOr<BillingOwnershipAcknowledgementV1>> Handle(RecoverBillingOwnershipIssueQuery message,
        CancellationToken ct) => access.ExecuteAsync(message.Proof, (_, token) => store.RecoverIssueAsync(message.Key, token), ct);
}
