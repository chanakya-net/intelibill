using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Why each currently affiliated shop may trade now, which facts authorise it and when that changes next.
/// One repeatable-read transaction and one evaluation instant per response; only licensing-owned facts are read,
/// and a section's facts are read only when the live grant may see that section.
/// </summary>
public sealed class ReadAccessOverviewQueryHandler(ISubscriptionStatusStore store, IAccessReportingReader reader,
    ISubscriptionAccessFactsReader facts, IEntitlementSynchronizationReader synchronization, ReportingCursors cursors,
    SubscriptionStatusClocks clocks)
{
    public const string Kind = "overview";

    public Task<ErrorOr<AccessOverviewV1>> Handle(ReadAccessOverviewQuery query, CancellationToken ct)
    {
        var (caller, account, shop, limit, after) = query;
        return store.InReportingTransactionAsync<AccessOverviewV1>(async token =>
        {
            var partitions = await ReportingReadScope.AuthorizeAsync(store, clocks.Session, caller, token);
            if (partitions.IsError)
            {
                return partitions.Errors;
            }

            var cursor = ReportingCursor.Decode(cursors.Protector, after, Kind, account, shop);
            if (!ReportingReadScope.ValidPage(account, shop, limit) || cursor.IsError
                || cursor.Value is { Fingerprint: null or "" } or { LastShop: null })
            {
                return Errors.Reporting.InvalidPage;
            }

            if (cursor.Value is { } prior && !prior.SameView(partitions.Value))
            {
                return Errors.Reporting.Restart;
            }

            await store.UseAccountAsync(account, token);
            if (!await reader.AccountExistsAsync(account, token))
            {
                return Errors.Reporting.NotFound;
            }

            var roster = await reader.ReadRosterAsync(account, shop, cursor.Value?.LastShop, limit + 1, token);
            if (roster is null)
            {
                return Errors.Reporting.NotFound;
            }

            if (cursor.Value is { } seen && seen.Fingerprint != roster.Fingerprint)
            {
                return Errors.Reporting.Restart;
            }

            return await BuildAsync(new(account, shop, partitions.Value, limit, roster), token);
        }, ct);
    }

    private sealed record Request(Guid Account, Guid? Shop, string[] Partitions, int Limit, ReportingRoster Roster)
    {
        internal bool May(string partition) => Partitions.Contains(partition);
    }

    private sealed record ShopFacts(SubscriptionTermStatusV1? Status, NextChangeV1? Next, RestrictionRow[] Restrictions,
        ClosureRow? Closure, EntitlementSynchronizationV1? Sync, DeviceWindowRow? Devices);

    private async Task<AccessOverviewV1> BuildAsync(Request request, CancellationToken ct)
    {
        var at = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        var page = request.Roster.Shops.Take(request.Limit).ToArray();
        var ids = page.Select(item => item.ShopId).ToArray();
        // Restrictions are always read: whether trading is blocked is safe to show; their detail is partitioned.
        var detailed = request.May(ReportingPartitions.Restrictions);
        var restrictions = detailed ? await reader.ReadRestrictionsAsync(request.Account, ids, ct) : [];
        var blockedScopes = detailed
            ? restrictions.Where(row => row.EffectiveAt <= at).Select(row => row.ShopId).ToHashSet()
            : (await reader.ReadBlockedScopesAsync(request.Account, ids, at, ct)).ToHashSet();
        var closures = request.May(ReportingPartitions.Closures) ? await reader.ReadClosuresAsync(request.Account, ids, ct) : [];
        var devices = request.May(ReportingPartitions.Devices)
            ? (await reader.ReadDevicesAsync(request.Account, ids, at, ct)).ToDictionary(row => row.ShopId) : [];
        var sync = request.May(ReportingPartitions.Propagation)
            ? await synchronization.ReadAsync(request.Account, ids, ct) : new Dictionary<Guid, EntitlementSynchronizationV1>();
        var items = new List<ShopAccessV1>(page.Length);
        foreach (var item in page)
        {
            var (status, change) = request.May(ReportingPartitions.Access)
                ? await AgreementAsync(item.ShopId, at, request.May(ReportingPartitions.Commercial), ct) : (null, null);
            var applying = restrictions.Where(row => row.ShopId is null || row.ShopId == item.ShopId).ToArray();
            var facts = new ShopFacts(
                status,
                change,
                applying,
                closures.FirstOrDefault(row => row.ShopId == item.ShopId),
                sync.GetValueOrDefault(item.ShopId),
                devices.GetValueOrDefault(item.ShopId));
            items.Add(Shop(request, item, at, blockedScopes.Contains(null) || blockedScopes.Contains(item.ShopId), facts));
        }
        await AttachRevisionsAsync(request.Account, items, ct);
        var cursor = request.Roster.Shops.Count > page.Length
            ? new ReportingCursor(1, Kind, request.Account, request.Shop, request.Partitions, request.Roster.Fingerprint,
                page[^1].ShopId).Encode(cursors.Protector) : null;
        var closedAt = request.May(ReportingPartitions.Closures) ? await reader.ReadAccountClosedAtAsync(request.Account, ct) : null;
        return new(ReportingPartitions.SchemaVersion, request.Shop is null ? "Account" : "Shop", request.Account, request.Shop,
            at, request.Partitions, AccountState(request, restrictions, closedAt, at, blockedScopes.Contains(null)), [.. items], cursor);
    }

    private async Task AttachRevisionsAsync(Guid account, List<ShopAccessV1> items, CancellationToken ct)
    {
        var terms = items.Select(shop => shop.Access?.TermId).OfType<Guid>().Distinct().ToArray();
        if (terms.Length == 0)
        {
            return;
        }

        var changes = (await reader.ReadAgreementDecisionsAsync(account, terms, ct))
            .ToLookup(row => row.TermId, row => new AgreementDecisionV1(row.Source, row.Id, row.Revision));
        for (var index = 0; index < items.Count; index++)
        {
            var shop = items[index];
            if (shop.Access is not { Revision: { } revision } access)
            {
                continue;
            }

            items[index] = shop with { Access = access with { Revision = revision with { Decisions = [.. changes[revision.TermId]] } } };
        }
    }

    private async Task<(SubscriptionTermStatusV1? Status, NextChangeV1? Next)> AgreementAsync(Guid shop, DateTimeOffset at,
        bool commercial, CancellationToken ct)
    {
        var coverage = await facts.ReadShopAsync(shop, ct, at);
        var status = SubscriptionStatusProjection.Choose(coverage, at, commercial);
        var change = await AgreementBasis.FirstChangeAsync(coverage, status, AgreementBasis.Candidates(coverage, status, at),
            instant => facts.ReadShopAsync(shop, ct, instant));
        return change is not { } found ? (status, null)
            : (status, new NextChangeV1(found.At, found.Causes, found.Later?.State ?? "PendingActivation", found.Later?.Basis));
    }

    /// <summary>
    /// Only causes the grant may see are named. Without the agreement and closure sections an unblocked shop is
    /// reported as <c>Unknown</c>, never <c>Allowed</c>, so commercial or closure state cannot be inferred.
    /// </summary>
    private static ShopAccessV1 Shop(Request request, RosterShop item, DateTimeOffset at, bool restricted, ShopFacts facts)
    {
        var blocked = new List<string>();
        if (request.May(ReportingPartitions.Access) && !AgreementBasis.AllowsTrading(facts.Status))
        {
            blocked.Add("Agreement");
        }

        if (restricted)
        {
            blocked.Add("Restriction");
        }

        if (facts.Closure is not null)
        {
            blocked.Add("Closure");
        }

        var known = request.May(ReportingPartitions.Access) && request.May(ReportingPartitions.Closures);
        var trading = blocked.Count > 0 ? "Blocked" : known ? "Allowed" : "Unknown";
        return new(item.ShopId, item.ShopName, trading, [.. blocked],
            request.May(ReportingPartitions.Access) ? AgreementBasis.Project(facts.Status, facts.Next) : null,
            request.May(ReportingPartitions.Restrictions)
                ? [.. facts.Restrictions.Where(row => row.ShopId is not null).Select(row => Restriction(row, at))] : null,
            request.May(ReportingPartitions.Closures)
                ? new ClosureStateV1(facts.Closure is null ? "Open" : "Closed", facts.Closure?.ClosureId, facts.Closure?.ClosedAt)
                : null,
            request.May(ReportingPartitions.Propagation) ? PropagationV1.From(facts.Sync) : null,
            request.May(ReportingPartitions.Devices) ? Devices(facts.Devices) : null);
    }

    private static AccountRestrictionStateV1 AccountState(Request request, IReadOnlyList<RestrictionRow> restrictions,
        DateTimeOffset? closedAt, DateTimeOffset at, bool blocked)
    {
        var account = restrictions.Where(row => row.ShopId is null).ToArray();
        return new(request.May(ReportingPartitions.Restrictions) ? [.. account.Select(row => Restriction(row, at))] : null,
            blocked, closedAt);
    }

    private static RestrictionFactV1 Restriction(RestrictionRow row, DateTimeOffset at) =>
        new(row.Id, row.ShopId is null ? "Account" : "Shop", row.ShopId, row.Mode, row.Version, row.RecordedAt, row.EffectiveAt,
            row.EffectiveAt <= at);

    private static DeviceWindowV1 Devices(DeviceWindowRow? row) => row is null
        ? new(0, 0, null, null, null, null, null, null, null, "Unknown")
        : new(row.Devices, row.OutstandingPermits, row.KnownPermitEnd, row.LastContactAt, row.LastSynchronizedAt,
            row.LastPermitIssuedAt, row.AuthorityVerifiedAt, row.AccountRevision, row.ShopRevision, "Unknown");
}
