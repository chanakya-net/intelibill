namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentFulfilmentShopRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid TermId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public DateTimeOffset? CoverageFrom { get; set; }
    public Guid? SlotAssignmentId { get; set; }
    public Guid? ReplacementId { get; set; }
}
