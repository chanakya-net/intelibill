using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

public sealed record TransferSchedule(Guid TermId, DateTimeOffset StartsAt, DateTimeOffset? PaidThroughAt,
    DateTimeOffset? AccessEndsAt);
public sealed record TransferSummary(Guid TransferId, Guid ShopId, string ShopName, Guid DestinationAccountId,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);
public sealed record TransferReview(Guid TransferId, long ProposalRevision, string TermsDigest,
    Guid SourceAccountId, string SourceAccountName, Guid DestinationAccountId, string? DestinationAccountName,
    Guid ShopId, string ShopName, Guid SourceAffiliationId, Guid SourceTermId, string Treatment,
    DateTimeOffset CutoverAt, DateTimeOffset SourcePaidThroughAt, DateTimeOffset ExpiresAt, int? MemberAllowance,
    TransferSchedule[] SourceTerms, TransferSchedule[] DestinationTerms, CoverageTransferConsentStatusV1[] Consents,
    int ObservedPermitCount, DateTimeOffset? ObservedPermitDeadline, bool DisconnectedQueuesUnknown, string? Blocker,
    string ReviewDigest, string? ApprovalState);

public interface ICoverageTransferApprovalStore
{
    Task<StoredTransferApproval?> LookupAsync(Guid source, Guid key, CancellationToken ct);
    Task<ErrorOr<StoredTransferApproval>> DecideAsync(
        AdminSessionCaller caller,
        TransferReview shown,
        CoverageTransferReviewObservation checkedAtMerchant,
        (TransferApprovalRequest Request, string Hash) submission,
        DateTimeOffset mfa,
        CancellationToken ct);
    Task<TransferSummary[]> ListAdminAsync(Guid source, CancellationToken ct);
    Task<ErrorOr<TransferReview>> ReviewAsync(Guid source, Guid transfer, CancellationToken ct);
}

/// <summary>
/// The answer to an approval whose operation key is already recorded, shared by the approval handler and the store that
/// records the decision.
/// </summary>
public static class CoverageTransferApprovals
{
#pragma warning disable CA1062 // An explicit null guard on caller and prior would change exception behavior.
    public static ErrorOr<StoredTransferApproval> Replay(StoredTransferApproval prior, AdminSessionCaller caller,
        Guid transfer, string hash) => prior.Actor == caller.AdminId && prior.Hash == hash && prior.Approval.TransferId == transfer
        ? prior : Errors.Billing.OperationPayloadMismatch;
#pragma warning restore CA1062
}
