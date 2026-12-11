namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class DueMerchantEntitlementReconciliationResult
{
    public Guid? AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? AffiliationRequestId { get; set; }
}
