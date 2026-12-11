namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundAccessDecisionRecord
{
    public Guid AccountId { get; set; }
    public Guid DecisionId { get; set; }
    public Guid ApprovalId { get; set; }
    public Guid RefundRequestId { get; set; }
    public string Treatment { get; set; } = null!;
    public Guid? TermId { get; set; }
    public long? TermRevision { get; set; }
    public DateTimeOffset? EffectiveAt { get; set; }
    public DateTimeOffset? PreviousPaidThrough { get; set; }
    public DateTimeOffset? PreviousAccessEndsAt { get; set; }
    public DateTimeOffset? NewPaidThrough { get; set; }
    public DateTimeOffset? NewAccessEndsAt { get; set; }
    public int ShopCount { get; set; }
    public string Shops { get; set; } = null!;
    public DateTimeOffset DecidedAt { get; set; }
}
