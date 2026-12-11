namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferProgressRecord
{
    public Guid TransferId { get; set; }
    public Guid SourceAccountId { get; set; }
    public int Sequence { get; set; }
    public string State { get; set; } = null!;
    public Guid EventId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
