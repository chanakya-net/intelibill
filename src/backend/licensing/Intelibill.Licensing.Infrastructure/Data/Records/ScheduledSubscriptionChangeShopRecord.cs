namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledSubscriptionChangeShopRecord
{
    public Guid AccountId { get; set; }
    public Guid ChangeId { get; set; }
    public Guid ShopId { get; set; }
    public Guid RequestId { get; set; }
    public string ShopName { get; set; } = null!;
}
