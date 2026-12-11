namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledCapacityReductionRecord
{
    public Guid AccountId { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid PreviewId { get; set; }
    public Guid TermId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public string State { get; set; } = null!;
    public string? Reason { get; set; }
    public string? Conflicts { get; set; }
    public Guid TargetPlanVersionId { get; set; }
    public int PriorCapacity { get; set; }
    public int TargetCapacity { get; set; }
    public int PriorMemberAllowance { get; set; }
    public int TargetMemberAllowance { get; set; }
    public string TargetMode { get; set; } = null!;
    public int SourceShopCount { get; set; }
    public string SourceShopHash { get; set; } = null!;
    public int RetainedShopCount { get; set; }
    public string RetainedShopHash { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public string ObservationDigest { get; set; } = null!;
    public long AmountPaise { get; set; }
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset RenewalEndsAt { get; set; }
    public long ExpectedSourceRevision { get; set; }
    public long ResolutionGeneration { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ReceiptId { get; set; }
    public DateTimeOffset? PaymentEffectiveAt { get; set; }
    public int? GraceDaysIncluded { get; set; }
    public DateTimeOffset? FundedAt { get; set; }
    public Guid? ReserveEvent { get; set; }
    public Guid? ConsumeEvent { get; set; }
    public DateTimeOffset? ReserveExpiresAt { get; set; }
    public Guid? SuccessorTermId { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string SnapshotHash { get; set; } = null!;
    public string Snapshot { get; set; } = null!;
}
