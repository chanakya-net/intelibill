namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundRequestRecord
{
    public Guid AccountId { get; set; }
    public Guid RefundRequestId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ConfirmationId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ManualReceiptId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public long PaymentAmountPaise { get; set; }
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public DateTimeOffset RequestedAt { get; set; }
    public string BusinessReference { get; set; } = null!;
}
