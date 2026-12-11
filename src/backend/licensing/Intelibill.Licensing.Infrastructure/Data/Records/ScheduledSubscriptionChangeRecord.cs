namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledSubscriptionChangeRecord
{
    public Guid ChangeId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public long Revision { get; set; }
    public string Kind { get; set; } = null!;
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string PolicyVersion { get; set; } = null!;
    public int ShopCount { get; set; }
    public string ShopHash { get; set; } = null!;
    public Guid? WithdrawsChangeId { get; set; }
}
