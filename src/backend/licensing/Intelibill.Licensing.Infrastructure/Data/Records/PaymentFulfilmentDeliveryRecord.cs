namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentFulfilmentDeliveryRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ShopId { get; set; }
    public long ShopRevision { get; set; }
}
