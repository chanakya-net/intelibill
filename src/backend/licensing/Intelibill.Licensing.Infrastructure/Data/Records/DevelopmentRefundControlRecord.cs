namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentRefundControlRecord
{
    public string Receipt { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string Outcome { get; set; } = null!;
    public DateTimeOffset? AvailableAt { get; set; }
}
