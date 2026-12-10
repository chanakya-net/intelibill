using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

public static class BillingOwnershipTransferErrors
{
    public static Error Invalid => Error.Validation("Billing.OwnershipTransferInvalid", "Review and confirm the transfer details.");
    public static Error Missing => Error.NotFound("Billing.OwnershipTransferMissing", "This ownership transfer is unavailable.");
    public static Error Stale => Error.Conflict("Billing.OwnershipTransferConflict", "The billing authority or transfer has changed.");
}

public interface IBillingOwnershipTransferStore
{
    Task<ErrorOr<BillingOwnershipAcknowledgementV1>> IssueAsync(VerifiedBillingDelegation proof, Guid account,
        IssueBillingOwnershipTransferV1 request, CancellationToken ct);
    Task<BillingOwnershipInboxV1> InboxAsync(Guid? after, CancellationToken ct);
    Task<ErrorOr<BillingOwnershipProposalV1>> PreviewAsync(Guid transfer, CancellationToken ct);
    Task<ErrorOr<BillingOwnershipOutcomeV1>> AcceptAsync(IBillingDelegationScope scope, VerifiedBillingDelegation proof,
        Guid transfer, AcceptBillingOwnershipTransferV1 request, CancellationToken ct);
    Task<ErrorOr<BillingOwnershipAcknowledgementV1>> RecoverIssueAsync(Guid key, CancellationToken ct);
    Task<ErrorOr<BillingOwnershipOutcomeV1>> RecoverAcceptAsync(Guid key, CancellationToken ct);
}
