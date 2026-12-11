namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageExceptionConsentEventRecord
{
    public Guid Id { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ExceptionId { get; set; }
    public long ProposalRevision { get; set; }
    public string TermsDigest { get; set; } = null!;
    public string Leg { get; set; } = null!;
    public Guid AffiliationRequestId { get; set; }
    public Guid TermId { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public Guid OperationKey { get; set; }
    public string Kind { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset RequestedEarlyStartAt { get; set; }
    public DateTimeOffset PaidCutoverAt { get; set; }
    public DateTimeOffset NormalRenewalAt { get; set; }
    public string OverlapDisposition { get; set; } = null!;
    public int MemberAllowance { get; set; }
    public int? ActiveMembers { get; set; }
    public string? SeatHash { get; set; }
}
