namespace Intelibill.Licensing.Domain.Entities;

/// <summary>
/// One numbered plan version. Draft saves advance the revision, and publication freezes the commercial facts.
/// Its identity never changes; it moves only Draft to Published to Retired, one revision per change.
/// </summary>
public sealed class PlanVersion
{
    public const string Currency = "INR";

    private PlanVersion(Guid id, Guid planId, int versionNumber, DateTimeOffset createdAt, Guid createdByAdminId)
    {
        Id = id;
        PlanId = planId;
        VersionNumber = versionNumber;
        Status = CatalogueVersionStatus.Draft;
        CurrencyCode = Currency;
        CreatedAt = createdAt;
        CreatedByAdminId = createdByAdminId;
        Name = string.Empty;
    }

    public Guid Id { get; private set; }
    public Guid PlanId { get; private set; }
    public int VersionNumber { get; private set; }
    public CatalogueVersionStatus Status { get; private set; }
    public int Revision { get; private set; }
    public CatalogueSource Source { get; private set; }
    public Guid? SourceVersionId { get; private set; }
    public int? SourceExpectedVersion { get; private set; }
    public string Name { get; private set; }
    public string CurrencyCode { get; private set; }
    public long? MonthlyPricePaise { get; private set; }
    public long? AnnualPricePaise { get; private set; }
    public int? IncludedShops { get; private set; }
    public int? MembersPerShop { get; private set; }
    public bool? ExtraShopsOffered { get; private set; }
    public long? ExtraShopMonthlyPricePaise { get; private set; }
    public long? ExtraShopAnnualPricePaise { get; private set; }
    public string? CustomerTermsVersion { get; private set; }
    public string? RefundPolicyVersion { get; private set; }
    public string? NegotiationReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedByAdminId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid UpdatedByAdminId { get; private set; }

    public PlanDraftFacts Facts => new(Name, MonthlyPricePaise, AnnualPricePaise, IncludedShops, MembersPerShop,
        ExtraShopsOffered, ExtraShopMonthlyPricePaise, ExtraShopAnnualPricePaise, CustomerTermsVersion,
        RefundPolicyVersion, NegotiationReason);

    /// <summary>The first version of a new plan.</summary>
    public static PlanVersion Draft(Guid id, Guid planId, PlanDraftFacts facts, Guid adminId, DateTimeOffset now,
        CatalogueSource source)
    {
        var version = new PlanVersion(id, planId, 1, now, adminId) { Source = source };
        version.Revise(facts, adminId, now);
        return version;
    }

    /// <summary>
    /// A draft that succeeds this published or retired version: same plan and source, a higher number, and the
    /// source revision it was opened from.
    /// </summary>
    public PlanVersion Successor(Guid id, int versionNumber, PlanDraftFacts facts, Guid adminId, DateTimeOffset now)
    {
        if (Status == CatalogueVersionStatus.Draft || versionNumber <= VersionNumber)
        {
            throw new InvalidOperationException("A successor retains its published source.");
        }

        var version = new PlanVersion(id, PlanId, versionNumber, now, adminId)
        {
            Source = Source,
            SourceVersionId = Id,
            SourceExpectedVersion = Revision,
        };
        version.Revise(facts, adminId, now);
        return version;
    }

#pragma warning disable CA1062 // An explicit null guard on facts would change exception behavior.
    /// <summary>Replace every fact of this draft (a full replacement) and advance its revision.</summary>
    public void Revise(PlanDraftFacts facts, Guid adminId, DateTimeOffset now)
    {
        if (Status != CatalogueVersionStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft plan version can be revised.");
        }

        Name = facts.Name;
        MonthlyPricePaise = facts.MonthlyPricePaise;
        AnnualPricePaise = facts.AnnualPricePaise;
        IncludedShops = facts.IncludedShops;
        MembersPerShop = facts.MembersPerShop;
        ExtraShopsOffered = facts.ExtraShopsOffered;
        ExtraShopMonthlyPricePaise = facts.ExtraShopMonthlyPricePaise;
        ExtraShopAnnualPricePaise = facts.ExtraShopAnnualPricePaise;
        CustomerTermsVersion = facts.CustomerTermsVersion;
        RefundPolicyVersion = facts.RefundPolicyVersion;
        NegotiationReason = facts.NegotiationReason;
        Touch(adminId, now);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on prepared and trial would change exception behavior.
    /// <summary>
    /// Publish the draft confirmed by <paramref name="prepared"/> with the published trial policy it names, and
    /// return the confirmation evidence (same administrator, same instant) to store with it.
    /// </summary>
    public CataloguePublication Publish(CataloguePreparation prepared, TrialPolicyVersion trial, DateTimeOffset now)
    {
        if (Source == CatalogueSource.Unknown || prepared.VersionId != Id || prepared.PlanId != PlanId
            || prepared.ExpectedVersion != Revision || prepared.TrialPolicyVersionId != trial.Id
            || trial.Status != CatalogueVersionStatus.Published || trial.Source != Source)
        {
            throw new InvalidOperationException("Publication requires matching confirmation evidence.");
        }

        Transition(CatalogueVersionStatus.Draft, CatalogueVersionStatus.Published, prepared.AdminId, now);
        return new CataloguePublication(Id, prepared.AdminId, prepared.OperationKey, now);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on successor would change exception behavior.
    /// <summary>Retire this published version because <paramref name="successor"/> is published in its place.</summary>
    public void RetireFor(PlanVersion successor, Guid adminId, DateTimeOffset now)
    {
        if (successor.PlanId != PlanId || successor.VersionNumber <= VersionNumber
            || successor.Status != CatalogueVersionStatus.Draft)
        {
            throw new InvalidOperationException("A plan retirement needs evidence or a published successor.");
        }

        Transition(CatalogueVersionStatus.Published, CatalogueVersionStatus.Retired, adminId, now);
    }
#pragma warning restore CA1062

    /// <summary>Retire this published version on an administrator's request and return the retirement evidence.</summary>
    public CatalogueRetirement Retire(Guid adminId, Guid operationKey, string reason, DateTimeOffset now)
    {
        var expectedVersion = Revision;
        Transition(CatalogueVersionStatus.Published, CatalogueVersionStatus.Retired, adminId, now);
        return new CatalogueRetirement(Id, PlanId, adminId, operationKey, expectedVersion, reason, now);
    }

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
