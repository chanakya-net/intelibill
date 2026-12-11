namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureReopeningRecord
{
    public Guid Id { get; set; }
    public Guid ClosureId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public long Version { get; set; }
    public long PriorRevision { get; set; }
    public bool OpensShop { get; set; }
    public Guid TermId { get; set; }
    public string Basis { get; set; } = null!;
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset PaidThrough { get; set; }
    public DateTimeOffset AccessEndsAt { get; set; }
    public string ImpactDigest { get; set; } = null!;
    public string OwnerConsentAction { get; set; } = null!;
    public Guid OwnerConsentUserId { get; set; }
    public DateTimeOffset OwnerConsentAt { get; set; }
    public string OwnerConsentReference { get; set; } = null!;
    public string OwnerConsentEvidence { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public DateTimeOffset EvaluatedAt { get; set; }
    public DateTimeOffset ReopenedAt { get; set; }
    public Guid ReopenedBy { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public Guid OperationKey { get; set; }
    public string PayloadDigest { get; set; } = null!;
    public Guid EventId { get; set; }
}
