namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentRoutingEventRecord
{
    public long Sequence { get; set; }
    public Guid AccountId { get; set; }
    public Guid AttemptId { get; set; }
    public string Kind { get; set; } = null!;
    public string? Reason { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
