namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewaySessionRecord
{
    public string ProviderOrderReference { get; set; } = null!;
    public Guid AccountId { get; set; }
    public Guid AttemptId { get; set; }
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? OrderId { get; set; }
    public string ProviderAccountId { get; set; } = "local-simulator";
    public string Environment { get; set; } = "Development";
    public string ConfigurationVersion { get; set; } = "development-simulator/1";
}
