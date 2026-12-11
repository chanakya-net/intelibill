namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class BillingLookupShopLabelsView
{
    public Guid? AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public string? Name { get; set; }
    public string? Reference { get; set; }
    public Guid? RequestId { get; set; }
}
