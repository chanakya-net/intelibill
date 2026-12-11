namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityChangeQuoteRecord
{
    public Guid AccountId { get; set; }
    public Guid QuoteId { get; set; }
    public Guid TermId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public string Outcome { get; set; } = null!;
    public string? Reason { get; set; }
    public Guid? SourcePlanVersionId { get; set; }
    public Guid TargetPlanVersionId { get; set; }
    public int PriorCapacity { get; set; }
    public int TargetCapacity { get; set; }
    public int PriorMemberAllowance { get; set; }
    public int TargetMemberAllowance { get; set; }
    public int ShopCount { get; set; }
    public string ShopHash { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public long? PurchasedGrossPaise { get; set; }
    public long TargetGrossPaise { get; set; }
    public long? DifferencePaise { get; set; }
    public long? AmountPaise { get; set; }
    public DateTimeOffset IntervalStartsAt { get; set; }
    public DateTimeOffset PaidThrough { get; set; }
    public long? TotalSeconds { get; set; }
    public long? RemainingSeconds { get; set; }
    public string ProrationVersion { get; set; } = null!;
    public string? ProviderId { get; set; }
    public string? ProviderAccountId { get; set; }
    public string? ProviderEnvironment { get; set; }
    public string? ProviderConfigurationVersion { get; set; }
    public long? RoutingRevision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string SnapshotHash { get; set; } = null!;
    public string Snapshot { get; set; } = null!;
    public string BusinessReference { get; set; } = null!;
}
