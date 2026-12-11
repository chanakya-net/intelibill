namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentTrialConversionRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ShopId { get; set; }
    public Guid TrialTermId { get; set; }
    public DateTimeOffset PaidStartsAt { get; set; }
}
