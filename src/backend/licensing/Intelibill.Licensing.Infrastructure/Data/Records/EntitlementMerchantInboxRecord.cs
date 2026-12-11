namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementMerchantInboxRecord
{
    public Guid EventId { get; set; }
    public string Kind { get; set; } = null!;
    public Guid AccountId { get; set; }
    public string Digest { get; set; } = null!;
    public byte[] Payload { get; set; } = null!;
    public string Assertion { get; set; } = null!;
    public string PublicKey { get; set; } = null!;
}
