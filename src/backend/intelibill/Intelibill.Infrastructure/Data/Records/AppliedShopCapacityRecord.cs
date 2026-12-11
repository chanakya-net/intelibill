namespace Intelibill.Infrastructure.Data.Records;

internal sealed class AppliedShopCapacityRecord
{
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid AffiliationId { get; set; }
    public long Revision { get; set; }
    public Guid AppliedEvent { get; set; }
    public int Members { get; set; }
    public DateTimeOffset PaidThrough { get; set; }
}
