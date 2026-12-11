namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutTrialSourceRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ShopId { get; set; }
    public Guid TrialTermId { get; set; }
    public int Revision { get; set; }
    public DateTimeOffset EndsAt { get; set; }
}
