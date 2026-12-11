namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ReductionObserveShopsResult
{
    public Guid? ShopId { get; set; }
    public Guid? AffiliationId { get; set; }
    public int? ActiveMembers { get; set; }
    public string? SeatHash { get; set; }
    public bool? HasPendingAffiliation { get; set; }
}
