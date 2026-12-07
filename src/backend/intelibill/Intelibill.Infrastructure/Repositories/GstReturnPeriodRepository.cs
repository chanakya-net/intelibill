using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class GstReturnPeriodRepository(ApplicationDbContext context) : IGstReturnPeriodRepository
{
    public async Task EnsureExistsAsync(GstReturnPeriodKey key, CancellationToken cancellationToken = default)
    {
        if (!context.Database.IsNpgsql())
        {
            var tracked = context.GstReturnPeriods.Local.Any(p => MatchesKey(p, key));
            var exists = tracked || await context.GstReturnPeriods.AnyAsync(
                p => p.ShopId == key.ShopId
                    && p.Gstin == key.Gstin
                    && p.ReturnType == key.ReturnType
                    && p.PeriodStart == key.PeriodStart,
                cancellationToken);
            if (!exists)
            {
                context.GstReturnPeriods.Add(
                    GstReturnPeriod.Open(key.ShopId, key.Gstin, key.ReturnType, key.PeriodKind, key.PeriodStart));
            }

            return;
        }

        await InsertIfMissingAsync(key, cancellationToken);
    }

    public async Task<GstReturnPeriodLock> LockForTransitionAsync(
        GstReturnPeriodKey key,
        CancellationToken cancellationToken = default)
    {
        if (!context.Database.IsNpgsql())
        {
            await EnsureExistsAsync(key, cancellationToken);
            var found = context.GstReturnPeriods.Local.FirstOrDefault(p => MatchesKey(p, key))
                ?? await context.GstReturnPeriods.FirstOrDefaultAsync(
                    p => p.ShopId == key.ShopId
                        && p.Gstin == key.Gstin
                        && p.ReturnType == key.ReturnType
                        && p.PeriodStart == key.PeriodStart,
                    cancellationToken);
            return found is null
                ? new GstReturnPeriodLock(RowLockOutcome.NotFound, null)
                : new GstReturnPeriodLock(RowLockOutcome.Acquired, found);
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The GST return period lock must be taken inside a transaction.");
        }

        var previousTimeout = await ReadLockTimeoutAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Standard, cancellationToken);

        List<GstReturnPeriod> rows;
        try
        {
            await InsertIfMissingAsync(key, cancellationToken);
            rows = await context.GstReturnPeriods
                .FromSql($"""
                    SELECT *, xmin FROM gst_return_periods
                    WHERE shop_id = {key.ShopId}
                        AND gstin = {key.Gstin}
                        AND return_type = {(int)key.ReturnType}
                        AND period_start = {key.PeriodStart}
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
        }
        catch (Exception ex) when (IsLockTimeout(ex))
        {
            return new GstReturnPeriodLock(RowLockOutcome.TimedOut, null);
        }

        await RestoreLockTimeoutAsync(previousTimeout, cancellationToken);
        return rows.Count == 0
            ? new GstReturnPeriodLock(RowLockOutcome.NotFound, null)
            : new GstReturnPeriodLock(RowLockOutcome.Acquired, rows[0]);
    }

    public Task<GstReturnPeriod?> GetAsync(
        Guid shopId,
        string gstin,
        GstReturnType returnType,
        DateOnly periodStart,
        CancellationToken cancellationToken = default) =>
        context.GstReturnPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(
                p => p.ShopId == shopId
                    && p.Gstin == gstin
                    && p.ReturnType == returnType
                    && p.PeriodStart == periodStart,
                cancellationToken);

    public async Task<IReadOnlyList<GstReturnPeriod>> GetForFiscalYearAsync(
        Guid shopId,
        string gstin,
        int fiscalYearStart,
        CancellationToken cancellationToken = default)
    {
        var first = new DateOnly(fiscalYearStart, 4, 1);
        var last = first.AddYears(1).AddDays(-1);
        return await context.GstReturnPeriods
            .AsNoTracking()
            .Where(p => p.ShopId == shopId
                && p.Gstin == gstin
                && p.PeriodStart >= first
                && p.PeriodStart <= last)
            .OrderBy(p => p.PeriodStart)
            .ThenBy(p => p.ReturnType)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<GstReturnPeriodEvent>> GetEventsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> periodIds,
        CancellationToken cancellationToken = default)
    {
        if (periodIds.Count == 0)
        {
            return [];
        }

        return await context.GstReturnPeriodEvents
            .AsNoTracking()
            .Where(e => e.ShopId == shopId && periodIds.Contains(e.GstReturnPeriodId))
            .OrderBy(e => e.OccurredAt)
            .ToListAsync(cancellationToken);
    }

    public async Task AddEventAsync(
        GstReturnPeriodEvent periodEvent,
        CancellationToken cancellationToken = default) =>
        await context.GstReturnPeriodEvents.AddAsync(periodEvent, cancellationToken);

    public async Task<GstReturnFiledCoveringLock> LockFiledCoveringAsync(
        Guid shopId,
        string gstin,
        DateOnly monthStart,
        CancellationToken cancellationToken = default)
    {
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        if (!context.Database.IsNpgsql())
        {
            var rows = await context.GstReturnPeriods
                .Where(p => p.ShopId == shopId
                    && p.Gstin == gstin
                    && p.Status == GstReturnStatus.Filed
                    && p.PeriodStart <= monthStart
                    && p.PeriodEnd >= monthEnd)
                .OrderBy(p => p.ReturnType)
                .ThenBy(p => p.PeriodStart)
                .ToListAsync(cancellationToken);
            return new GstReturnFiledCoveringLock(RowLockOutcome.Acquired, rows);
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Locking covering filed GST returns requires an open transaction.");
        }

        var previousTimeout = await ReadLockTimeoutAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Standard, cancellationToken);

        List<GstReturnPeriod> locked;
        try
        {
            locked = await context.GstReturnPeriods
                .FromSql($"""
                    SELECT *, xmin FROM gst_return_periods
                    WHERE shop_id = {shopId}
                        AND gstin = {gstin}
                        AND status = {(int)GstReturnStatus.Filed}
                        AND period_start <= {monthStart}
                        AND period_end >= {monthEnd}
                    ORDER BY return_type, period_start
                    FOR SHARE
                    """)
                .ToListAsync(cancellationToken);
        }
        catch (Exception ex) when (IsLockTimeout(ex))
        {
            return new GstReturnFiledCoveringLock(RowLockOutcome.TimedOut, []);
        }

        await RestoreLockTimeoutAsync(previousTimeout, cancellationToken);
        return new GstReturnFiledCoveringLock(RowLockOutcome.Acquired, locked);
    }

    public Task<DateOnly?> GetLatestLockedPeriodEndAsync(Guid shopId, CancellationToken cancellationToken = default) =>
        context.GstReturnPeriods
            .AsNoTracking()
            .Where(p => p.ShopId == shopId
                && (p.Status == GstReturnStatus.Prepared || p.Status == GstReturnStatus.Filed))
            .MaxAsync(p => (DateOnly?)p.PeriodEnd, cancellationToken);

    public async Task<GstReturnStatus> GetStatusForShareAsync(
        Guid shopId,
        GstReturnType returnType,
        DateOnly periodStart,
        CancellationToken cancellationToken = default)
    {
        if (!context.Database.IsNpgsql())
        {
            var statuses = await context.GstReturnPeriods
                .AsNoTracking()
                .Where(p => p.ShopId == shopId
                    && p.ReturnType == returnType
                    && p.PeriodStart == periodStart)
                .OrderByDescending(p => p.Status)
                .Select(p => p.Status)
                .ToListAsync(cancellationToken);
            return statuses.Count == 0 ? GstReturnStatus.Open : statuses[0];
        }

        var inTransaction = context.Database.CurrentTransaction is not null;
        string? previousTimeout = null;
        if (inTransaction)
        {
            previousTimeout = await ReadLockTimeoutAsync(cancellationToken);
            await context.SetLockTimeoutAsync(LockWait.Standard, cancellationToken);
        }

        var rows = await context.Database
            .SqlQuery<int>($"""
                SELECT status AS "Value" FROM gst_return_periods
                WHERE shop_id = {shopId}
                    AND return_type = {(int)returnType}
                    AND period_start = {periodStart}
                ORDER BY status DESC
                LIMIT 1
                FOR SHARE
                """)
            .ToListAsync(cancellationToken);

        if (previousTimeout is not null)
        {
            await RestoreLockTimeoutAsync(previousTimeout, cancellationToken);
        }

        return rows.Count == 0 ? GstReturnStatus.Open : (GstReturnStatus)rows[0];
    }

    public async Task<IReadOnlyList<CarriedForwardBucket>> GetCarriedForwardCountsAsync(
        Guid shopId,
        string gstin,
        GstReturnMonth fromMonth,
        GstReturnMonth toMonth,
        CancellationToken cancellationToken = default)
    {
        var rows = await context.GstOutwardLines
            .AsNoTracking()
            .Where(l => l.ShopId == shopId
                && l.Gstin == gstin
                && l.EntryKind == GstLedgerEntryKind.Original
                && l.ReturnPeriod >= fromMonth.Value
                && l.ReturnPeriod <= toMonth.Value
                && l.ReturnPeriod != (l.DocDate.Year * 100 + l.DocDate.Month))
            .GroupBy(l => new { l.ReturnPeriod, IsRegistered = l.BuyerGstin != null })
            .Select(g => new CarriedForwardBucket(g.Key.ReturnPeriod, g.Key.IsRegistered, g.Count()))
            .ToListAsync(cancellationToken);

        return rows;
    }

    private async Task InsertIfMissingAsync(GstReturnPeriodKey key, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO gst_return_periods (
                id, shop_id, gstin, return_type, period_kind, period_start, period_end, status, created_at)
            VALUES (
                {Guid.NewGuid()}, {key.ShopId}, {key.Gstin}, {(int)key.ReturnType}, {(int)key.PeriodKind},
                {key.PeriodStart}, {key.PeriodEnd}, {(int)GstReturnStatus.Open}, {DateTimeOffset.UtcNow})
            ON CONFLICT (shop_id, gstin, return_type, period_start) DO NOTHING
            """,
            cancellationToken);
    }

    private async Task<string> ReadLockTimeoutAsync(CancellationToken cancellationToken) =>
        (await context.Database
            .SqlQuery<string>($"SELECT current_setting('lock_timeout') AS \"Value\"")
            .ToListAsync(cancellationToken)).Single();

    private Task<int> RestoreLockTimeoutAsync(string previousTimeout, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync(
            $"SELECT set_config('lock_timeout', {previousTimeout}, true)",
            cancellationToken);

    private static bool MatchesKey(GstReturnPeriod period, GstReturnPeriodKey key) =>
        period.ShopId == key.ShopId
        && period.Gstin == key.Gstin
        && period.ReturnType == key.ReturnType
        && period.PeriodStart == key.PeriodStart;

    private static bool IsLockTimeout(Exception ex) =>
        (ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState
        == PostgresErrorCodes.LockNotAvailable;
}
