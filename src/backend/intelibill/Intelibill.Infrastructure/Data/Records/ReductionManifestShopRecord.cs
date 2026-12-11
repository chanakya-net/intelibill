namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ReductionManifestShopRecord
{
    public Guid AccountId { get; set; }
    public Guid ScheduleId { get; set; }
    public long Generation { get; set; }
    public int PageIndex { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public bool Retained { get; set; }
    public int ExpectedActiveMembers { get; set; }
    public string ExpectedSeatHash { get; set; } = null!;
}
