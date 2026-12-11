namespace Intelibill.Infrastructure.Data.Views;

internal sealed class MerchantEntitlementBindingsView
{
    public Guid? Id { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? RequestId { get; set; }
    public string? Kind { get; set; }
}
