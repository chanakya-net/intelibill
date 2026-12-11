namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentConfirmationRecord
{
    public Guid ConfirmationId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ManualReceiptId { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
    public string Facts { get; set; } = null!;
    public string BusinessReference { get; set; } = null!;
}
