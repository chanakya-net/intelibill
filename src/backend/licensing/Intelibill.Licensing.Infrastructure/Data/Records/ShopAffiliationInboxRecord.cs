namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopAffiliationInboxRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid RequestId { get; set; }
    public string Digest { get; set; } = null!;
    public string Status { get; set; } = null!;
}
