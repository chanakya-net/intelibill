namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentProviderBindingRecord
{
    public string Pin { get; set; } = null!;
    public string ProfileId { get; set; } = null!;
    public string? CredentialReference { get; set; }
    public string? WebhookReference { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
    public string Provenance { get; set; } = "PlatformOwner";
}
