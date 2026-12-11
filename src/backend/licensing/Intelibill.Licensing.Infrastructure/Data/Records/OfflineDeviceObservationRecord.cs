namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OfflineDeviceObservationRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public string DeviceRef { get; set; } = null!;
    public string Observation { get; set; } = null!;
    public DateTimeOffset ObservedAt { get; set; }
    public Guid? PermitId { get; set; }
    public DateTimeOffset? NotBefore { get; set; }
    public DateTimeOffset? ValidUntil { get; set; }
    public string? PermitLimit { get; set; }
    public long? AccountRevision { get; set; }
    public long? ShopRevision { get; set; }
    public DateTimeOffset? AuthorityVerifiedAt { get; set; }
}
