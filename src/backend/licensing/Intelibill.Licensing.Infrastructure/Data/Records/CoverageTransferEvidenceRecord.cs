namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferEvidenceRecord
{
    public Guid TransferId { get; set; }
    public string Side { get; set; } = null!;
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public string Mode { get; set; } = null!;
    public int Capacity { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public DateTimeOffset? PaidThroughAt { get; set; }
    public DateTimeOffset? AccessEndsAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
