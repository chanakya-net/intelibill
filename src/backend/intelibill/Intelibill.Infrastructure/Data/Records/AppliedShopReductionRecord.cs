namespace Intelibill.Infrastructure.Data.Records;

internal sealed class AppliedShopReductionRecord
{
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid PredecessorTermId { get; set; }
    public Guid SuccessorTermId { get; set; }
    public Guid AffiliationId { get; set; }
    public Guid ScheduleId { get; set; }
    public long Generation { get; set; }
    public Guid AppliedEvent { get; set; }
    public int Members { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset PaidThrough { get; set; }
}
