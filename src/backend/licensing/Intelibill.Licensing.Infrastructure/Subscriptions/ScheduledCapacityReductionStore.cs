using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledCapacityReductionStore(LicensingDbContext db, ICapacityChangeQuoteStore quotes,
    TimeProvider clock) : IScheduledCapacityReductionStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal DateTimeOffset TransportNow => EntitlementSnapshotsV1.Instant(clock);

    public async Task<StoredReductionPreview?> FindPreviewByOperationAsync(Guid account, Guid operationKey, CancellationToken ct)
    {
        var row = await db.Set<CapacityReductionPreviewRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.AccountId == account
                && persistedRow.OperationKey == operationKey))
            .Select(
                persistedRow => new PreviewRow(persistedRow.Snapshot, persistedRow.ActorId, persistedRow.RequestHash))
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(
                JsonSerializer.Deserialize<CapacityReductionPreviewV1>(row.Snapshot, Json)!,
                row.ActorId,
                row.RequestHash);
    }

    public async Task<CapacityReductionPreviewV1?> FindPreviewAsync(Guid account, Guid term, Guid previewId, CancellationToken ct)
    {
        var json = await db.Set<CapacityReductionPreviewRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.TermId == term)
                && persistedRow.PreviewId == previewId))
            .Select(persistedRow => persistedRow.Snapshot)
            .SingleOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<CapacityReductionPreviewV1>(json, Json);
    }

    public async Task<IReadOnlyDictionary<Guid, ReductionObservedShopV1>> PreviewShopsMapAsync(
        Guid account,
        Guid previewId,
        CancellationToken ct)
    {
        var rows = await db.Set<CapacityReductionPreviewShopRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.AccountId == account
                && persistedRow.PreviewId == previewId))
            .OrderBy(persistedRow => persistedRow.ShopId)
            .Select(
                persistedRow => new ObservedShopRow(
                persistedRow.ShopId,
                persistedRow.AffiliationRequestId,
                (int)persistedRow.ActiveMembers,
                persistedRow.SeatHash))
            .ToListAsync(ct);
        return rows.ToDictionary(
                r => r.ShopId,
                r => new ReductionObservedShopV1(r.ShopId, r.AffiliationRequestId, r.ActiveMembers, r.SeatHash, true));
    }

    public async Task<CapacityReductionShopPageV1?> PreviewShopsPageAsync(
        Guid account,
        Guid term,
        Guid previewId,
        Guid? after,
        CancellationToken ct)
    {
        var allowance = await db.Set<CapacityReductionPreviewRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.TermId == term)
                && persistedRow.PreviewId == previewId))
            .Select(persistedRow => (int?)persistedRow.TargetMemberAllowance)
            .SingleOrDefaultAsync(ct);
        if (allowance is not { } limit)
        {
            return null;
        }

        var rows = await db.Set<CapacityReductionPreviewShopRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.PreviewId == previewId)
                && ((after == null
                || persistedRow.ShopId.CompareTo(after.GetValueOrDefault()) > 0))))
            .OrderBy(persistedRow => persistedRow.ShopId)
            .Take(CapacityReductionsV1.PageSize + 1)
            .Select(
                persistedRow => new PreviewShopRow(
                persistedRow.ShopId,
                persistedRow.ShopName,
                persistedRow.AffiliationRequestId,
                (int)persistedRow.ActiveMembers,
                persistedRow.ExceedsAllowance))
            .ToListAsync(ct);
        var items = rows
            .Take(CapacityReductionsV1.PageSize)
            .Select(
                r => new CapacityReductionShopV1(
                r.ShopId,
                r.Name,
                r.AffiliationRequestId,
                r.ActiveMembers,
                r.ExceedsAllowance,
                Math.Max(0, r.ActiveMembers - limit))).ToArray();
        return new(account, previewId, items, rows.Count > items.Length ? items[^1].ShopId : null);
    }

    public async Task<bool> SavePreviewAsync(
        CapacityReductionPreviewV1 p,
        CapacityChangeSource source,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed,
        Guid actor,
        Guid key,
        string requestHash,
        Guid replay,
        CancellationToken ct)
    {
        // Children first, header last: the deferred key on (account_id, preview_id, replay_id) ties every shop row to
        // the header written with the same delegation use. A shop is written only while it is still affiliated under
        // the request and name the source read.
        var shops = source.Shops
            .OrderBy(s => s.ShopId).ToArray();
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        var written = await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.capacity_reduction_preview_shops
                                (account_id, preview_id, shop_id, shop_name, affiliation_request_id, active_members, seat_hash,
                                 exceeds_allowance, replay_id)
                            SELECT a.account_id, {p.PreviewId}, a.shop_id, a.shop_name, a.request_id, s.active_members, s.seat_hash,
                                s.exceeds, {replay}
                            FROM unnest(
                                {shops
            .Select(s => s.ShopId).ToArray()},
                                {shops
            .Select(s => s.Name).ToArray()},
                                {shops
            .Select(s => s.RequestId).ToArray()},
                                {shops
            .Select(s => observed[s.ShopId].ActiveMembers).ToArray()},
                                {shops
            .Select(s => observed[s.ShopId].SeatHash).ToArray()},
                                {shops
            .Select(s => observed[s.ShopId].ActiveMembers > p.TargetMemberAllowance).ToArray()})
                                AS s(shop_id, shop_name, request_id, active_members, seat_hash, exceeds)
                            JOIN public.current_shop_affiliations a ON a.account_id = {p.AccountId} AND a.shop_id = s.shop_id
                                AND a.request_id = s.request_id AND a.shop_name = s.shop_name
                            """,
                ct);
        if (written != shops.Length)
        {
            return false;
        }

        {
            var statementRow = CreateCapacityReductionPreviewRecordForSavePreview(p, actor, key, requestHash, replay);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            await statementWrite.SaveChangesAsync(ct);
        }

        return true;
    }

    public async Task<StoredScheduledReduction?> FindScheduleByOperationAsync(Guid account, Guid operationKey, CancellationToken ct) =>
        ToStored(await Schedules(account).Where(r => r.OperationKey == operationKey).SingleOrDefaultAsync(ct));

    public async Task<StoredScheduledReduction?> FindActiveScheduleAsync(Guid account, Guid term, CancellationToken ct) =>
        ToStored(await Schedules(account).Where(r => r.TermId == term)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.ScheduleId).FirstOrDefaultAsync(ct));

    public async Task<StoredScheduledReduction?> FindScheduleAsync(Guid account, Guid term, Guid scheduleId, CancellationToken ct) =>
        ToStored(await Schedules(account).Where(r => r.TermId == term && r.ScheduleId == scheduleId).SingleOrDefaultAsync(ct));

    public async Task<StoredScheduledReduction?> FindScheduleByOrderAsync(Guid account, Guid orderId, CancellationToken ct) =>
        ToStored(await Schedules(account).Where(r => r.OrderId == orderId).SingleOrDefaultAsync(ct));

    public Task<StoredReductionShop[]> ScheduleShopsAsync(
        Guid account,
        Guid scheduleId,
        CancellationToken ct) =>
        db.Set<ScheduledCapacityReductionShopRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.ScheduleId == scheduleId))
        .OrderBy(persistedRow => persistedRow.ShopId)
        .Select(
            persistedRow => new StoredReductionShop(
            persistedRow.ShopId,
            persistedRow.ShopName,
            persistedRow.AffiliationRequestId,
            persistedRow.Retained,
            (int)persistedRow.ActiveMembers,
            persistedRow.SeatHash))
        .ToArrayAsync(ct);

    public async Task<CapacityReductionShopPageV1?> ScheduleShopsPageAsync(
        Guid account,
        Guid term,
        Guid scheduleId,
        Guid? after,
        CancellationToken ct)
    {
        var allowance = await db.Set<ScheduledCapacityReductionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.TermId == term)
                && persistedRow.ScheduleId == scheduleId))
            .Select(persistedRow => (int?)persistedRow.TargetMemberAllowance)
            .SingleOrDefaultAsync(ct);
        if (allowance is not { } limit)
        {
            return null;
        }

        var rows = await db.Set<ScheduledCapacityReductionShopRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.ScheduleId == scheduleId)
                && ((after == null
                || persistedRow.ShopId.CompareTo(after.GetValueOrDefault()) > 0))))
            .OrderBy(persistedRow => persistedRow.ShopId)
            .Take(CapacityReductionsV1.PageSize + 1)
            .Select(
                persistedRow => new ScheduleShopRow(
                persistedRow.ShopId,
                persistedRow.ShopName,
                persistedRow.AffiliationRequestId,
                persistedRow.Retained,
                (int)persistedRow.ActiveMembers))
            .ToListAsync(ct);
        var items = rows
            .Take(CapacityReductionsV1.PageSize)
            .Select(
                r => new CapacityReductionShopV1(
                r.ShopId,
                r.Name,
                r.AffiliationRequestId,
                r.ActiveMembers,
                r.ActiveMembers > limit,
                Math.Max(0, r.ActiveMembers - limit),
                r.Retained)).ToArray();
        return new(
                account,
                scheduleId,
                items,
                rows.Count > items.Length ? items[^1].ShopId : null);
    }

    public async Task<ReductionScheduleWrite> SaveScheduleAsync(
        ScheduledCapacityReductionV1 s,
        CapacityChangeSource source,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed,
        HashSet<Guid> retained,
        long expectedSourceRevision,
        Guid actor,
        Guid key,
        string requestHash,
        Guid replay,
        CancellationToken ct)
    {
        var shops = source.Shops
            .OrderBy(item => item.ShopId).ToArray();
        try
        {
            // Children first, header last, tied by the deferred key on (account_id, schedule_id, replay_id).
            if (await SaveScheduleShopsAsync(s, shops, observed, retained, replay, ct) != shops.Length)
            {
                return ReductionScheduleWrite.SourceChanged;
            }

            {
                var statementRow = CreateScheduledCapacityReductionRecordForSaveSchedule(
                    s,
                    actor,
                    key,
                    requestHash,
                    replay,
                    expectedSourceRevision);
                await using var statementWrite = await db.CreateStatementWriteAsync(ct);
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }

            return ReductionScheduleWrite.Saved;
        }
        catch (PostgresException error) when (error.ConstraintName == "single_active_scheduled_reduction")
        {
            return ReductionScheduleWrite.AlreadyScheduled;
        }
    }

    // A shop is written only while it is still affiliated under the request and name the source read.
    // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
    private Task<int> SaveScheduleShopsAsync(
        ScheduledCapacityReductionV1 s,
        CapacityChangeSourceShop[] shops,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed,
        HashSet<Guid> retained,
        Guid replay,
        CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"""
                            INSERT INTO public.scheduled_capacity_reduction_shops
                                (account_id, schedule_id, shop_id, shop_name, affiliation_request_id, retained, active_members, seat_hash, replay_id)
                            SELECT a.account_id, {s.ScheduleId}, a.shop_id, a.shop_name, a.request_id, x.kept, x.active_members, x.seat_hash, {replay}
                            FROM unnest(
                                {shops
        .Select(x => x.ShopId).ToArray()},
                                {shops
        .Select(x => x.Name).ToArray()},
                                {shops
        .Select(x => x.RequestId).ToArray()},
                                {shops
        .Select(x => retained.Contains(x.ShopId)).ToArray()},
                                {shops
        .Select(x => observed[x.ShopId].ActiveMembers).ToArray()},
                                {shops
        .Select(x => observed[x.ShopId].SeatHash).ToArray()})
                                AS x(shop_id, shop_name, request_id, kept, active_members, seat_hash)
                            JOIN public.current_shop_affiliations a ON a.account_id = {s.AccountId} AND a.shop_id = x.shop_id
                                AND a.request_id = x.request_id AND a.shop_name = x.shop_name
                            """,
            ct);
}
