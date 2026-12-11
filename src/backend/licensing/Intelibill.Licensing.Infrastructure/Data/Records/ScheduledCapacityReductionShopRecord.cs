namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledCapacityReductionShopRecord
{
    public Guid AccountId { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid AffiliationRequestId { get; set; }
    public bool Retained { get; set; }
    public int ActiveMembers { get; set; }
    public string SeatHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
}
