namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementAccountHeadRecord
{
    public Guid AccountId { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset UpstreamVerifiedAt { get; set; }
    public string Restriction { get; set; } = null!;
    public long? ReleasedRevision { get; set; }
    public long? PreviousReleaseRevision { get; set; }
}
