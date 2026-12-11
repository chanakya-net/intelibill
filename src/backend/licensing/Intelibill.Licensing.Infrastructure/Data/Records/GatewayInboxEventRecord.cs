namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class GatewayInboxEventRecord
{
    public Guid InboxId { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string ProviderEventId { get; set; } = null!;
    public string Kind { get; set; } = null!;
    public string? ProviderOrderReference { get; set; }
    public string? ProviderPaymentReference { get; set; }
    public byte[] BodySha256 { get; set; } = null!;
    public byte[] ProtectedEvidence { get; set; } = null!;
    public DateTimeOffset ReceivedAt { get; set; }
}
