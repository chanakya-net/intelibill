namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageReplacementExceptionApprovalRecord
{
    public Guid ApprovalId { get; set; }
    public Guid ExceptionId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public long Generation { get; set; }
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public DateTimeOffset AuthorizedAt { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public Guid OperationKey { get; set; }
    public string PayloadDigest { get; set; } = null!;
    public long ExpectedProposalRevision { get; set; }
    public string ExpectedSourceHash { get; set; } = null!;
    public string ExpectedTermsDigest { get; set; } = null!;
    public long ExpectedGrantVersion { get; set; }
    public string Disposition { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public Guid PrepareEvent { get; set; }
    public DateTimeOffset PrepareExpiresAt { get; set; }
    public Guid? ConsumeEvent { get; set; }
    public Guid? AbortEvent { get; set; }
    public string State { get; set; } = null!;
    public string? OutcomeReason { get; set; }
    public int? MerchantPermitCount { get; set; }
    public DateTimeOffset? MerchantMaxPermitEnd { get; set; }
    public string? MerchantPermitDigest { get; set; }
    public Guid? ConsumeReceiptEvent { get; set; }
    public Guid? CourtesyGrantId { get; set; }
    public Guid? CourtesyTermId { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
}
