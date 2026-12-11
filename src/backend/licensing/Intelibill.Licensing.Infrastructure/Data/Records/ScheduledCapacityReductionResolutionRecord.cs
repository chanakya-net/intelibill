namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledCapacityReductionResolutionRecord
{
    public Guid AccountId { get; set; }
    public Guid ResolutionId { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public long Generation { get; set; }
    public string ObservationDigest { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
