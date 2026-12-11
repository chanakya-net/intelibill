namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentRestorationHoldRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ManualReceiptId { get; set; }
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset HeldAt { get; set; }
    public long? AccountRevision { get; set; }
    public string? Restriction { get; set; }
    public DateTimeOffset? UpstreamVerifiedAt { get; set; }
}
