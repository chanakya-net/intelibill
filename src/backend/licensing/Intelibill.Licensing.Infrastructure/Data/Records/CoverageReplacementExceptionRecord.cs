namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageReplacementExceptionRecord
{
    public Guid ExceptionId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid? OrderId { get; set; }
    public long ProposalRevision { get; set; }
    public Guid OutgoingShopId { get; set; }
    public string OutgoingShopName { get; set; } = null!;
    public Guid OutgoingAffiliationId { get; set; }
    public Guid IncomingShopId { get; set; }
    public string IncomingShopName { get; set; } = null!;
    public Guid IncomingAffiliationId { get; set; }
    public int Capacity { get; set; }
    public int MemberAllowance { get; set; }
    public DateTimeOffset NormalRenewalAt { get; set; }
    public DateTimeOffset RequestedEarlyStartAt { get; set; }
    public DateTimeOffset PaidCutoverAt { get; set; }
    public string OverlapDisposition { get; set; } = null!;
    public DateTimeOffset? ObservedPermitDeadline { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public DateTimeOffset? LastContactAt { get; set; }
    public DateTimeOffset? LastSynchronizedAt { get; set; }
    public int ObservedPermitCount { get; set; }
    public string RequestReason { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid RequesterId { get; set; }
    public int RequesterRevision { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public string TermsDigest { get; set; } = null!;
    public string State { get; set; } = null!;
    public string? Reason { get; set; }
    public Guid? OutgoingConsentEvent { get; set; }
    public Guid? OutgoingRevokeEvent { get; set; }
    public Guid? OutgoingActorId { get; set; }
    public long? OutgoingAuthorityVersion { get; set; }
    public int? OutgoingActiveMembers { get; set; }
    public string? OutgoingSeatHash { get; set; }
    public DateTimeOffset? OutgoingConsentedAt { get; set; }
    public Guid? IncomingConsentEvent { get; set; }
    public Guid? IncomingRevokeEvent { get; set; }
    public Guid? IncomingActorId { get; set; }
    public long? IncomingAuthorityVersion { get; set; }
    public int? IncomingActiveMembers { get; set; }
    public string? IncomingSeatHash { get; set; }
    public DateTimeOffset? IncomingConsentedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
}
