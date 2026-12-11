namespace Intelibill.Infrastructure.Data.Records;

internal sealed class MerchantCoverageExceptionDecisionRecord
{
    public Guid EventId { get; set; }
    public Guid ExceptionId { get; set; }
    public Guid ApprovalId { get; set; }
    public long Generation { get; set; }
    public string Phase { get; set; } = null!;
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid OutgoingShopId { get; set; }
    public Guid OutgoingAffiliationId { get; set; }
    public Guid IncomingShopId { get; set; }
    public Guid IncomingAffiliationId { get; set; }
    public DateTimeOffset RequestedEarlyStartAt { get; set; }
    public DateTimeOffset PaidCutoverAt { get; set; }
    public DateTimeOffset NormalRenewalAt { get; set; }
    public string OverlapDisposition { get; set; } = null!;
    public int MemberAllowance { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string Digest { get; set; } = null!;
    public int PermitCount { get; set; }
    public DateTimeOffset? MaxPermitValidUntil { get; set; }
    public string PermitDigest { get; set; } = null!;
    public string FenceHash { get; set; } = null!;
    public string Outcome { get; set; } = null!;
    public string? Reason { get; set; }
    public byte[] Command { get; set; } = null!;
    public string Assertion { get; set; } = null!;
    public string PublicKey { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
