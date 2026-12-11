namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityReductionPreviewRecord
{
    public Guid AccountId { get; set; }
    public Guid PreviewId { get; set; }
    public Guid TermId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public Guid? SourcePlanVersionId { get; set; }
    public Guid TargetPlanVersionId { get; set; }
    public int PriorCapacity { get; set; }
    public int TargetCapacity { get; set; }
    public int PriorMemberAllowance { get; set; }
    public int TargetMemberAllowance { get; set; }
    public string TargetMode { get; set; } = null!;
    public int SourceShopCount { get; set; }
    public string SourceShopHash { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public string ObservationDigest { get; set; } = null!;
    public long AmountPaise { get; set; }
    public DateTimeOffset CurrentStartsAt { get; set; }
    public DateTimeOffset CurrentPaidThrough { get; set; }
    public DateTimeOffset RenewalEndsAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string SnapshotHash { get; set; } = null!;
    public string Snapshot { get; set; } = null!;
}
