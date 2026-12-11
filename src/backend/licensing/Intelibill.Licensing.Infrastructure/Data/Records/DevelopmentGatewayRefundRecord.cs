namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewayRefundRecord
{
    public string Reference { get; set; } = null!;
    public string Receipt { get; set; } = null!;
    public string PaymentReference { get; set; } = null!;
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
}
