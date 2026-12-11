namespace Intelibill.Licensing.Domain.Entities;

/// <summary>
/// One numbered version of the trial policy. The trial lasts a fixed 14 calendar days; its caps have no
/// unlimited value and stay missing until a manager records them.
/// </summary>
public sealed class TrialPolicyVersion
{
    public const int TrialDurationDays = 14;

    private TrialPolicyVersion(Guid id, int versionNumber, DateTimeOffset createdAt, Guid createdByAdminId)
    {
        Id = id;
        VersionNumber = versionNumber;
        Status = CatalogueVersionStatus.Draft;
        DurationDays = TrialDurationDays;
        CreatedAt = createdAt;
        CreatedByAdminId = createdByAdminId;
    }

    public Guid Id { get; private set; }
    public int VersionNumber { get; private set; }
    public CatalogueVersionStatus Status { get; private set; }
    public int Revision { get; private set; }
    public CatalogueSource Source { get; private set; }
    public Guid? SourceVersionId { get; private set; }
    public int? SourceExpectedVersion { get; private set; }
    public int DurationDays { get; private set; }
    public int? ActiveMemberCap { get; private set; }
    public int? MaxConcurrentTrialShops { get; private set; }
    public string? TrialTermsVersion { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedByAdminId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid UpdatedByAdminId { get; private set; }

    public TrialPolicyFacts Facts => new(ActiveMemberCap, MaxConcurrentTrialShops, TrialTermsVersion);

    /// <summary>The first trial policy version.</summary>
    public static TrialPolicyVersion Draft(Guid id, TrialPolicyFacts facts, Guid adminId, DateTimeOffset now,
        CatalogueSource source)
    {
        var version = new TrialPolicyVersion(id, 1, now, adminId) { Source = source };
        version.Revise(facts, adminId, now);
        return version;
    }

    /// <summary>
    /// A draft that succeeds this published or retired version: same source, a higher number, and the source
    /// revision it was opened from.
    /// </summary>
    public TrialPolicyVersion Successor(Guid id, int versionNumber, TrialPolicyFacts facts, Guid adminId,
        DateTimeOffset now)
    {
        if (Status == CatalogueVersionStatus.Draft || versionNumber <= VersionNumber)
        {
            throw new InvalidOperationException("A successor retains its published source.");
        }

        var version = new TrialPolicyVersion(id, versionNumber, now, adminId)
        {
            Source = Source,
            SourceVersionId = Id,
            SourceExpectedVersion = Revision,
        };
        version.Revise(facts, adminId, now);
        return version;
    }

#pragma warning disable CA1062 // An explicit null guard on facts would change exception behavior.
    public void Revise(TrialPolicyFacts facts, Guid adminId, DateTimeOffset now)
    {
        if (Status != CatalogueVersionStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft trial policy version can be revised.");
        }

        ActiveMemberCap = facts.ActiveMemberCap;
        MaxConcurrentTrialShops = facts.MaxConcurrentTrialShops;
        TrialTermsVersion = facts.TrialTermsVersion;
        Touch(adminId, now);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on prepared would change exception behavior.
    /// <summary>
    /// Publish the draft confirmed by <paramref name="prepared"/> and return the confirmation evidence
    /// (same administrator, same instant) to store with it.
    /// </summary>
    public CataloguePublication Publish(CataloguePreparation prepared, DateTimeOffset now)
    {
        if (Source == CatalogueSource.Unknown || prepared.VersionId != Id || prepared.PlanId is not null
            || prepared.ExpectedVersion != Revision)
        {
            throw new InvalidOperationException("Publication requires matching confirmation evidence.");
        }

        Transition(CatalogueVersionStatus.Draft, CatalogueVersionStatus.Published, prepared.AdminId, now);
        return new CataloguePublication(Id, prepared.AdminId, prepared.OperationKey, now);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on successor would change exception behavior.
    /// <summary>Retire this published version because <paramref name="successor"/> is published in its place.</summary>
    public void RetireFor(TrialPolicyVersion successor, Guid adminId, DateTimeOffset now)
    {
        if (successor.VersionNumber <= VersionNumber || successor.Status != CatalogueVersionStatus.Draft)
        {
            throw new InvalidOperationException("A trial policy is retired only by a published successor.");
        }

        Transition(CatalogueVersionStatus.Published, CatalogueVersionStatus.Retired, adminId, now);
    }
#pragma warning restore CA1062

    private void Transition(CatalogueVersionStatus from, CatalogueVersionStatus to, Guid adminId, DateTimeOffset now)
    {
        if (Status != from)
        {
            throw new InvalidOperationException("Invalid catalogue lifecycle transition.");
        }

        Status = to;
        Touch(adminId, now);
    }

    private void Touch(Guid adminId, DateTimeOffset now)
    {
        if (now < UpdatedAt)
        {
            throw new InvalidOperationException("A catalogue version is never updated in the past.");
        }

        Revision++;
        UpdatedAt = now;
        UpdatedByAdminId = adminId;
    }
}
