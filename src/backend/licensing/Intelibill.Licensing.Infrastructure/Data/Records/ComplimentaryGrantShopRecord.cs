namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantShopRecord
{
    public Guid GrantId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
}
