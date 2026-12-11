namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityIncreaseRecord
{
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ReceiptId { get; set; }
    public Guid ReserveEvent { get; set; }
    public Guid? ConsumeEvent { get; set; }
    public long TargetRevision { get; set; }
    public string State { get; set; } = null!;
    public string? Reason { get; set; }
    public int Capacity { get; set; }
    public int Members { get; set; }
    public long Gross { get; set; }
    public Guid PlanVersion { get; set; }
}
