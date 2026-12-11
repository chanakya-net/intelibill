namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopAffiliationDeliveryReceiptRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public string Status { get; set; } = null!;
}
