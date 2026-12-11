namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentAttemptRecord
{
    public Guid AttemptId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid ActorId { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public string SnapshotHash { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public long? SelectionRevision { get; set; }
}
