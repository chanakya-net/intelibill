namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentEventRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid AttemptId { get; set; }
    public Guid OrderId { get; set; }
    public string Kind { get; set; } = null!;
    public Guid? ActorId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public long Sequence { get; set; }
}
