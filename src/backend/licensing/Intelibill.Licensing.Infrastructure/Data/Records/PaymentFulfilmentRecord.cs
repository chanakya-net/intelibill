namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentFulfilmentRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid TermId { get; set; }
    public string PolicyVersion { get; set; } = null!;
    public DateTimeOffset FulfilledAt { get; set; }
    public Guid? ManualReceiptId { get; set; }
    public Guid? PredecessorTermId { get; set; }
    public DateTimeOffset? PaymentEffectiveAt { get; set; }
    public int? GraceDaysIncluded { get; set; }
    public string? RenewalPolicyVersion { get; set; }
    public DateTimeOffset? PlanSwitchAt { get; set; }
}
