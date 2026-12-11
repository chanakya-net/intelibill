namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityReductionPreviewShopRecord
{
    public Guid AccountId { get; set; }
    public Guid PreviewId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid AffiliationRequestId { get; set; }
    public int ActiveMembers { get; set; }
    public string SeatHash { get; set; } = null!;
    public bool ExceedsAllowance { get; set; }
    public Guid ReplayId { get; set; }
}
