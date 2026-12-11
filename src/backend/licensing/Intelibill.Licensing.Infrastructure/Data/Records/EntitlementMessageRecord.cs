namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementMessageRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public string Kind { get; set; } = null!;
    public byte[] Payload { get; set; } = null!;
    public string Digest { get; set; } = null!;
}
