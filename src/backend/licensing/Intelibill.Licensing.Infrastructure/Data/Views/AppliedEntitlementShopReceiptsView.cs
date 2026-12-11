namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class AppliedEntitlementShopReceiptsView
{
    public Guid? AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? AffiliationRequestId { get; set; }
    public long? ShopRevision { get; set; }
    public long? ClosureRevision { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
}
