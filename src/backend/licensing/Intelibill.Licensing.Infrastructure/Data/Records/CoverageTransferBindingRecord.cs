namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferBindingRecord
{
    public Guid TransferId { get; set; }
    public Guid PredecessorId { get; set; }
    public Guid SourceAccountId { get; set; }
    public Guid DestinationAccountId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid SourceTermId { get; set; }
    public Guid SlotOriginShopId { get; set; }
    public int MemberAllowance { get; set; }
    public Guid OwnerId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityRevision { get; set; }
    public DateTimeOffset CutoverAt { get; set; }
    public DateTimeOffset PaidThroughAt { get; set; }
}
