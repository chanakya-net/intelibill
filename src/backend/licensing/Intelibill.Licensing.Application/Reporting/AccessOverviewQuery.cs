using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Why each currently affiliated shop may trade now, which facts authorise it and when that changes next.
/// One repeatable-read transaction and one evaluation instant per response; only licensing-owned facts are read.
/// </summary>
public sealed class AccessOverviewQuery(ISubscriptionStatusStore store, IAccessReportingReader reader,
    ISubscriptionAccessFactsReader facts, IEntitlementSynchronizationReader synchronization, TimeProvider statusClock,
    TimeProvider sessionClock)
{
    public const string Kind = "overview";

    public Task<ErrorOr<AccessOverviewV1>> ReadAsync(AdminSessionCaller caller, Guid account, Guid? shop, int limit,
        string? after, CancellationToken ct)
    {
        var cursor = ReportingCursor.Decode(after, Kind, account, shop);
        if (!ReportingReadScope.ValidPage(account, shop, limit) || cursor.IsError)
            return Task.FromResult<ErrorOr<AccessOverviewV1>>(ReportingErrors.InvalidPage);
        return store.InReportingTransactionAsync<AccessOverviewV1>(async token =>
        {
            var partitions = await ReportingReadScope.AuthorizeAsync(store, sessionClock, caller, token);
            if (partitions.IsError) return partitions.Errors;
            if (cursor.Value is { } prior && !prior.SameView(partitions.Value)) return ReportingErrors.Restart;
            await store.UseAccountAsync(account, token);
            if (!await reader.AccountExistsAsync(account, token)) return ReportingErrors.NotFound;
            var roster = await reader.ReadRosterAsync(account, shop, cursor.Value?.LastShop, limit + 1, token);
            if (roster is null) return ReportingErrors.NotFound;
            if (cursor.Value is { } seen && seen.Fingerprint != roster.Fingerprint) return ReportingErrors.Restart;
            return await BuildAsync(new(account, shop, partitions.Value, limit, roster), token);
        }, ct);
    }

    private sealed record Request(Guid Account, Guid? Shop, string[] Partitions, int Limit, ReportingRoster Roster)
    {
        internal bool May(string partition) => Partitions.Contains(partition);
    }

    private async Task<AccessOverviewV1> BuildAsync(Request request, CancellationToken ct)
    {
        var at = SubscriptionStatusProjection.EvaluationInstant(statusClock);
        var page = request.Roster.Shops.Take(request.Limit).ToArray();
        var ids = page.Select(item => item.ShopId).ToArray();
        var restrictions = await reader.ReadRestrictionsAsync(request.Account, ids, ct);
        var closures = await reader.ReadClosuresAsync(request.Account, ids, ct);
        var devices = request.May(ReportingPartitions.Devices)
            ? (await reader.ReadDevicesAsync(request.Account, ids, at, ct)).ToDictionary(row => row.ShopId) : [];
        var sync = request.May(ReportingPartitions.Propagation)
            ? await synchronization.ReadAsync(request.Account, ids, ct) : new Dictionary<Guid, EntitlementSynchronizationV1>();
        var items = new List<ShopAccessV1>(page.Length);
        foreach (var item in page)
        {
            var applying = restrictions.Where(row => row.ShopId is null || row.ShopId == item.ShopId).ToArray();
            var closure = closures.FirstOrDefault(row => row.ShopId == item.ShopId);
            var access = await AgreementAsync(item.ShopId, at, request.May(ReportingPartitions.Commercial), applying, ct);
            items.Add(Shop(request, item, at, access, applying, closure, sync.GetValueOrDefault(item.ShopId),
                devices.GetValueOrDefault(item.ShopId)));
        }
        var next = request.Roster.Shops.Count > page.Length
            ? new ReportingCursor(1, Kind, request.Account, request.Shop, request.Partitions, request.Roster.Fingerprint,
                page[^1].ShopId).Encode() : null;
        return new(ReportingPartitions.SchemaVersion, request.Shop is null ? "Account" : "Shop", request.Account, request.Shop,
            at, request.Partitions, AccountState(request, restrictions, closures, at), [.. items], next);
    }

    private async Task<(SubscriptionTermStatusV1? Status, NextChangeV1? Next)> AgreementAsync(Guid shop, DateTimeOffset at,
        bool commercial, RestrictionRow[] restrictions, CancellationToken ct)
    {
        var coverage = await facts.ReadShopAsync(shop, ct, at);
        var status = SubscriptionStatusProjection.Choose(coverage, at, commercial);
        var starts = restrictions.Select(row => row.EffectiveAt).Where(instant => instant > at).ToArray();
        var change = AgreementBasis.FirstChange(coverage, status, starts, AgreementBasis.Candidates(coverage, status, starts, at));
        if (change is not { } found) return (status, null);
        var later = SubscriptionStatusProjection.Choose(await facts.ReadShopAsync(shop, ct, found.At), found.At, false);
        return (status, new NextChangeV1(found.At, found.Causes, later?.State ?? "PendingActivation", later?.Basis));
    }

    private static ShopAccessV1 Shop(Request request, RosterShop item, DateTimeOffset at,
        (SubscriptionTermStatusV1? Status, NextChangeV1? Next) access, RestrictionRow[] restrictions, ClosureRow? closure,
        EntitlementSynchronizationV1? sync, DeviceWindowRow? devices)
    {
        var blocked = new List<string>();
        if (!AgreementBasis.AllowsTrading(access.Status)) blocked.Add("Agreement");
        if (restrictions.Any(row => row.EffectiveAt <= at)) blocked.Add("Restriction");
        if (closure is not null) blocked.Add("Closure");
        return new(item.ShopId, item.ShopName, blocked.Count == 0 ? "Allowed" : "Blocked", [.. blocked],
            request.May(ReportingPartitions.Access) ? AgreementBasis.Project(access.Status, access.Next) : null,
            request.May(ReportingPartitions.Restrictions)
                ? [.. restrictions.Where(row => row.ShopId is not null).Select(row => Restriction(row, at))] : null,
            request.May(ReportingPartitions.Closures)
                ? new ClosureStateV1(closure is null ? "Open" : "Closed", closure?.ClosureId, closure?.ClosedAt) : null,
            request.May(ReportingPartitions.Propagation) ? PropagationV1.From(sync) : null,
            request.May(ReportingPartitions.Devices) ? Devices(devices) : null);
    }

    private static AccountRestrictionStateV1 AccountState(Request request, IReadOnlyList<RestrictionRow> restrictions,
        IReadOnlyList<ClosureRow> closures, DateTimeOffset at)
    {
        var account = restrictions.Where(row => row.ShopId is null).ToArray();
        return new(request.May(ReportingPartitions.Restrictions) ? [.. account.Select(row => Restriction(row, at))] : null,
            account.Any(row => row.EffectiveAt <= at),
            request.May(ReportingPartitions.Closures) ? closures.Where(row => row.AccountScope).Select(row => (DateTimeOffset?)row.ClosedAt)
                .Max() : null);
    }

    private static RestrictionFactV1 Restriction(RestrictionRow row, DateTimeOffset at) =>
        new(row.Id, row.ShopId is null ? "Account" : "Shop", row.ShopId, row.Mode, row.Version, row.RecordedAt, row.EffectiveAt,
            row.EffectiveAt <= at);

    private static DeviceWindowV1 Devices(DeviceWindowRow? row) => row is null
        ? new(0, 0, null, null, null, null, null, null, null, "Unknown")
        : new(row.Devices, row.OutstandingPermits, row.KnownPermitEnd, row.LastContactAt, row.LastSynchronizedAt,
            row.LastPermitIssuedAt, row.AuthorityVerifiedAt, row.AccountRevision, row.ShopRevision, "Unknown");
}
