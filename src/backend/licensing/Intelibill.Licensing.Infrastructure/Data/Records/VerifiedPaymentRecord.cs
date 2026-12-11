namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class VerifiedPaymentRecord
{
    public Guid AttemptId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string ProviderPaymentReference { get; set; } = null!;
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public DateTimeOffset CapturedAt { get; set; }
    public DateTimeOffset VerifiedAt { get; set; }
    public string CaptureTimeBasis { get; set; } = "ProviderCapture";
    public string BusinessReference { get; set; } = null!;
}
