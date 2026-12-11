namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class AppliedRefundDecisionsView
{
    public Guid? AccountId { get; set; }
    public Guid? DecisionId { get; set; }
    public Guid? ApprovalId { get; set; }
    public Guid? RefundRequestId { get; set; }
    public string? Treatment { get; set; }
    public Guid? TermId { get; set; }
    public long? TermRevision { get; set; }
    public DateTimeOffset? EffectiveAt { get; set; }
    public DateTimeOffset? PreviousPaidThrough { get; set; }
    public DateTimeOffset? PreviousAccessEndsAt { get; set; }
    public DateTimeOffset? NewPaidThrough { get; set; }
    public DateTimeOffset? NewAccessEndsAt { get; set; }
    public int? ShopCount { get; set; }
    public System.Text.Json.JsonDocument? Shops { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}
