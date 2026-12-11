namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewayPaymentRecord
{
    public string ProviderPaymentReference { get; set; } = null!;
    public string ProviderOrderReference { get; set; } = null!;
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public string State { get; set; } = null!;
    public DateTimeOffset CapturedAt { get; set; }
}
