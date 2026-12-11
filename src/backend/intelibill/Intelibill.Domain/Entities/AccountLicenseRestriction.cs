namespace Intelibill.Domain.Entities;

public sealed class AccountLicenseRestriction
{
    public Guid AccountId { get; init; }
    public long Revision { get; private set; }
    public DateTimeOffset UpstreamVerifiedAt { get; private set; }
    public string Restriction { get; private set; } = "";
    public long? ReleasedRevision { get; private set; }
    public DateTimeOffset? SuspensionEffectiveAt { get; private set; }
    public string? SuspensionExplanation { get; private set; }
    public long? PreviousReleaseRevision { get; private set; }
    public Guid EvidenceId { get; private set; }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public void Apply(long revision, DateTimeOffset verifiedAt, string restriction, long? releasedRevision, Guid evidence,
        DateTimeOffset? suspensionEffectiveAt = null, string? suspensionExplanation = null, long? previousReleaseRevision = null)
#pragma warning restore IB1004
    {
        Revision = revision;
        UpstreamVerifiedAt = verifiedAt;
        Restriction = restriction;
        ReleasedRevision = releasedRevision;
        SuspensionEffectiveAt = suspensionEffectiveAt;
        SuspensionExplanation = suspensionExplanation;
        PreviousReleaseRevision = previousReleaseRevision;
        EvidenceId = evidence;
    }
}
