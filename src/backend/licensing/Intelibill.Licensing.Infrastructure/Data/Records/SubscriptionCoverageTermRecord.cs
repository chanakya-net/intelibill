namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class SubscriptionCoverageTermRecord
{
    public Guid TermId { get; set; }
    public Guid AccountId { get; set; }
    public string Mode { get; set; } = null!;
    public int Capacity { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public string BusinessReference { get; set; } = null!;
}
