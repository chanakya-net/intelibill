namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaidFreshStartRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid TermId { get; set; }
    public string Kind { get; set; } = null!;
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset ReadyAt { get; set; }
    public long AccountRevision { get; set; }
    public long? ReleasedRevision { get; set; }
    public DateTimeOffset UpstreamVerifiedAt { get; set; }
}
