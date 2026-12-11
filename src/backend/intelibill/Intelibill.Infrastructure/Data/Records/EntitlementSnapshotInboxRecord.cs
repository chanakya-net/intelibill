namespace Intelibill.Infrastructure.Data.Records;

internal sealed class EntitlementSnapshotInboxRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public string Digest { get; set; } = null!;
    public byte[] Acknowledgement { get; set; } = null!;
}
