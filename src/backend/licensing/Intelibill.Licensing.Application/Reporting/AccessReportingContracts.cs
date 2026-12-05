using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Provider reporting sections a live grant may read. Each response names only the sections it was
/// authorised for, and every section-specific field is omitted (never null-filled) when it was not.
/// </summary>
public static class ReportingPartitions
{
    public const string Access = "Access";
    public const string Commercial = "Commercial";
    public const string Finance = "Finance";
    public const string CoverageReview = "CoverageReview";
    public const string Restrictions = "Restrictions";
    public const string Closures = "Closures";
    public const string Devices = "Devices";
    public const string Propagation = "Propagation";
    public const int SchemaVersion = 1;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
}

/// <summary>One shop's current basis and its next exact change, evaluated once for the whole response.</summary>
public sealed record AccessOverviewV1(int SchemaVersion, string Scope, Guid AccountId, Guid? ShopId,
    DateTimeOffset EvaluatedAt, string[] Partitions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountRestrictionStateV1? Account,
    ShopAccessV1[] Items, string? NextCursor);

/// <summary>Account-wide decisions, kept outside the paged shop list.</summary>
public sealed record AccountRestrictionStateV1(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RestrictionFactV1[]? Restrictions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Blocked,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ClosedAt);

public sealed record ShopAccessV1(Guid ShopId, string ShopName, string Trading, string[] BlockedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgreementBasisV1? Access,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RestrictionFactV1[]? Restrictions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClosureStateV1? Closure,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropagationV1? Propagation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeviceWindowV1? Devices);

/// <summary>
/// The agreement that authorises access now. <c>GraceEndsAt</c> is a computed policy boundary, labelled so;
/// <c>NextChange</c> is the earliest future instant at which basis, state or term would change.
/// </summary>
public sealed record AgreementBasisV1(string State, string? Basis, string EvidenceState, Guid? TermId, string TimeZone,
    DateTimeOffset? StartsAt, DateTimeOffset? PaidThrough, DateTimeOffset? GraceEndsAt, DateTimeOffset? AccessEndsAt,
    string GraceBoundary, SubscriptionRevisionV1? Revision, NextChangeV1? NextChange,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SubscriptionCommercialV1? Commercial);

/// <summary>Source-qualified agreement revision: the term identity plus its own retained change revisions.</summary>
public sealed record SubscriptionRevisionV1(string Source, Guid TermId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CancellationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? CancellationRevision,
    AgreementDecisionV1[] Decisions);

public sealed record AgreementDecisionV1(string Source, Guid Id, long Revision);

/// <summary><c>At</c> is null when the next change needs an operator decision and has no predicted time.</summary>
public sealed record NextChangeV1(DateTimeOffset? At, string[] Causes, string? StateAfter, string? BasisAfter);

/// <summary>
/// The newest saved merchant target beside the last merchant-acknowledged heads. <c>SourceVerifiedAt</c> is licensing's
/// own upstream time for the target; <c>MerchantAppliedAt</c> is the merchant's signed receipt time (null when unknown);
/// <c>EnforcementActivatedAt</c> is the merchant's confirmed enforcement activation instant (null while observe-only).
/// </summary>
public sealed record PropagationV1(string State, string Delivery, long DesiredAccountRevision, long DesiredShopRevision,
    DateTimeOffset SourceVerifiedAt, long? AcknowledgedAccountRevision, long? AcknowledgedShopRevision,
    DateTimeOffset? MerchantAppliedAt, string? Attention, DateTimeOffset? EnforcementActivatedAt = null)
{
    public static PropagationV1? From(EntitlementSynchronizationV1? sync) => sync is null ? null
        : new(sync.State, sync.Delivery, sync.SavedAccountRevision, sync.SavedShopRevision, sync.SavedVerifiedAt,
            sync.AppliedAccountRevision, sync.AppliedShopRevision, sync.LastSynchronizedAt, sync.Attention,
            sync.EnforcementActivatedAt);
}

public sealed record RestrictionFactV1(Guid Id, string Scope, Guid? ShopId, string Mode, long Version,
    DateTimeOffset RecordedAt, DateTimeOffset EffectiveAt, bool InForce);

public sealed record ClosureStateV1(string State, Guid? ClosureId, DateTimeOffset? ClosedAt);

/// <summary>Merchant-observed device evidence, aggregated over every observation bound to the current affiliation.</summary>
public sealed record DeviceWindowV1(int Devices, int OutstandingPermits, DateTimeOffset? KnownPermitEnd,
    DateTimeOffset? LastContactAt, DateTimeOffset? LastSynchronizedAt, DateTimeOffset? LastPermitIssuedAt,
    DateTimeOffset? AuthorityVerifiedAt, long? AccountRevision, long? ShopRevision, string DisconnectedQueues);

/// <summary>Immutable decisions, newest first, fenced at the first page's greatest key.</summary>
public sealed record AccountTimelineV1(int SchemaVersion, string Scope, Guid AccountId, Guid? ShopId,
    DateTimeOffset EvaluatedAt, string[] Partitions, TimelineItemV1[] Items, string? NextCursor);

public sealed record TimelineItemV1(string Family, string Kind, Guid SourceId, DateTimeOffset RecordedAt,
    DateTimeOffset? EffectiveAt, DateTimeOffset? EndsAt, DateTimeOffset? PreviousEndsAt, string Scope, Guid[] ShopIds,
    string RevisionSource, long? Revision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TermId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RelatedId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ExceptionId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DecisionReceiptV1[]? Receipts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TimelineCommercialV1? Commercial);

public sealed record DecisionReceiptV1(Guid ShopId, Guid AffiliationId, string State, DateTimeOffset? AppliedAt);

/// <summary>Frozen prices for commercial readers and payment operation references for Billing.</summary>
public sealed record TimelineCommercialV1(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? OrderId,
    long? PricePaise,
    string? Currency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RefundRequestId);

public static class ReportingErrors
{
    public static Error Denied => Error.Forbidden("Reporting.AccessDenied",
        "Only Support, Billing, Licensing Manager or Security administrators can read access reporting.");
    public static Error NotFound => Error.NotFound("Reporting.NotFound", "No access reporting exists for that account or shop.");
    public static Error InvalidPage => Error.Validation("Reporting.InvalidPage", "Choose a page size from 1 to 100 and a valid cursor.");
    public static Error Restart => Error.Conflict("Reporting.Restart",
        "The visible history changed since the first page. Start again from the first page.");
}
