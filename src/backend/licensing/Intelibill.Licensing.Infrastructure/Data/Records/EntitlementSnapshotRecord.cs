namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementSnapshotRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public long AccountRevision { get; set; }
    public long ShopRevision { get; set; }
    public long? ClosureRevision { get; set; }
    public short PublisherProtocol { get; set; } = 1;
}
