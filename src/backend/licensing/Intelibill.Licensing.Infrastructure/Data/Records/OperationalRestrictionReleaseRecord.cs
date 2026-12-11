namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionReleaseRecord
{
    public Guid Id { get; set; }
    public Guid RestrictionId { get; set; }
    public Guid AccountId { get; set; }
    public long Version { get; set; }
    public long PriorRevision { get; set; }
    public DateTimeOffset ReleasedAt { get; set; }
    public Guid ReleasedBy { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public string Reason { get; set; } = null!;
    public Guid OperationKey { get; set; }
    public string PayloadDigest { get; set; } = null!;
}
