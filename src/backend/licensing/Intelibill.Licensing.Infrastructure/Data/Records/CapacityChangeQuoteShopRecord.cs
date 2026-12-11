namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityChangeQuoteShopRecord
{
    public Guid AccountId { get; set; }
    public Guid QuoteId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid AffiliationRequestId { get; set; }
    public Guid ReplayId { get; set; }
}
