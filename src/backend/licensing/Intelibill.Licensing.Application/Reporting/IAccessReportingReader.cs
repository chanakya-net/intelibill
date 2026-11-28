namespace Intelibill.Licensing.Application.Reporting;

public sealed record RosterShop(Guid ShopId, string ShopName, Guid AffiliationId);

/// <summary>A page of the account's current affiliations plus a fingerprint of the whole bound roster.</summary>
public sealed record ReportingRoster(IReadOnlyList<RosterShop> Shops, string Fingerprint);

/// <summary>An unreleased restriction on the account or on one of the selected shops.</summary>
public sealed record RestrictionRow(Guid Id, Guid? ShopId, string Mode, long Version, DateTimeOffset RecordedAt,
    DateTimeOffset EffectiveAt);

/// <summary>A closure still in force on the shop's exact current affiliation.</summary>
public sealed record ClosureRow(Guid ShopId, Guid ClosureId, DateTimeOffset ClosedAt, bool AccountScope);

public sealed record DeviceWindowRow(Guid ShopId, int Devices, int OutstandingPermits, DateTimeOffset? KnownPermitEnd,
    DateTimeOffset? LastContactAt, DateTimeOffset? LastSynchronizedAt, DateTimeOffset? LastPermitIssuedAt,
    DateTimeOffset? AuthorityVerifiedAt, long? AccountRevision, long? ShopRevision);

/// <summary>One immutable decision. <c>SortKey</c> breaks recorded-time ties deterministically.</summary>
public sealed record TimelineRow(string Family, string Kind, Guid SourceId, DateTimeOffset RecordedAt,
    DateTimeOffset? EffectiveAt, DateTimeOffset? EndsAt, DateTimeOffset? PreviousEndsAt, string Scope, Guid[] ShopIds,
    string RevisionSource, long? Revision, Guid? TermId, string? Mode, Guid? RelatedId, Guid? OrderId, long? PricePaise,
    string? Currency, Guid? RefundRequestId, string SortKey, Guid? ExceptionId);

/// <summary>Visible families and the fenced seek window; <c>Fence</c> null on the first page.</summary>
public sealed record TimelineQuery(Guid Account, Guid? Shop, string[] Families, string[] Partitions, (DateTimeOffset At, string Key)? Fence,
    (DateTimeOffset At, string Key)? After, int Take);

public sealed record TimelineRead(IReadOnlyList<TimelineRow> Rows, long FenceCount,
    ILookup<Guid, DecisionReceiptV1> Receipts);

public sealed record TermDecisionRow(Guid TermId, string Source, Guid Id, long Revision);

/// <summary>Licensing-owned facts only, read under the account scope already set for the transaction.</summary>
public interface IAccessReportingReader
{
    Task<bool> AccountExistsAsync(Guid account, CancellationToken ct);

    /// <summary>Null when <paramref name="shop"/> is named and is not affiliated with the account now.</summary>
    Task<ReportingRoster?> ReadRosterAsync(Guid account, Guid? shop, Guid? afterShop, int take, CancellationToken ct);

    Task<IReadOnlyList<RestrictionRow>> ReadRestrictionsAsync(Guid account, Guid[] shops, CancellationToken ct);

    Task<Guid?[]> ReadBlockedScopesAsync(Guid account, Guid[] shops, DateTimeOffset at, CancellationToken ct);

    Task<TermDecisionRow[]> ReadAgreementDecisionsAsync(Guid account, Guid[] terms, CancellationToken ct);

    Task<IReadOnlyList<ClosureRow>> ReadClosuresAsync(Guid account, Guid[] shops, CancellationToken ct);

    /// <summary>The newest account closure still in force on any current affiliation, independent of the shop page.</summary>
    Task<DateTimeOffset?> ReadAccountClosedAtAsync(Guid account, CancellationToken ct);

    Task<IReadOnlyList<DeviceWindowRow>> ReadDevicesAsync(Guid account, Guid[] shops, DateTimeOffset at, CancellationToken ct);

    Task<TimelineRead> ReadTimelineAsync(TimelineQuery query, CancellationToken ct);
}
