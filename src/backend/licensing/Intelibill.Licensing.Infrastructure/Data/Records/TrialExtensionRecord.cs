namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class TrialExtensionRecord
{
    public Guid ExtensionId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset PreviousEndsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string PolicyVersion { get; set; } = null!;
}
