namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ReductionFenceShopsResult
{
    public Guid? ShopId { get; set; }
    public Guid? AffiliationId { get; set; }
    public string? State { get; set; }
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? AccessEndsAt { get; set; }
    public int? Capacity { get; set; }
    public int? Members { get; set; }
    public int? ActiveMembers { get; set; }
    public string? SeatHash { get; set; }
    public string? SuspensionMode { get; set; }
    public bool? Closed { get; set; }
    public string? AccountRestriction { get; set; }
}
