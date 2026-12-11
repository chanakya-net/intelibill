namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class RefundTargetShopsResult
{
    public Guid? ShopId { get; set; }
    public Guid? RequestId { get; set; }
    public string? ShopName { get; set; }
    public bool? Restricted { get; set; }
    public DateTimeOffset? ScheduledRestrictionAt { get; set; }
    public bool? Closed { get; set; }
    public DateTimeOffset? CourtesyEndsAt { get; set; }
}
