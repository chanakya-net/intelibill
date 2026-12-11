namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutOrderShopRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid AffiliationRequestId { get; set; }
    public Guid ReplayId { get; set; }
    public string? ShopReference { get; set; }
    public string? City { get; set; }
}
