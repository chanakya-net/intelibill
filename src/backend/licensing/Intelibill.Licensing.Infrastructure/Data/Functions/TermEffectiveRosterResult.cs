namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class TermEffectiveRosterResult
{
    public Guid? SlotOriginShopId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? AffiliationRequestId { get; set; }
    public DateTimeOffset? IntervalStartsAt { get; set; }
    public DateTimeOffset? IntervalEndsAt { get; set; }
    public Guid? SlotAssignmentId { get; set; }
    public Guid? HandoffId { get; set; }
    public long? HandoffGeneration { get; set; }
    public bool? IsFinalHolder { get; set; }
}
