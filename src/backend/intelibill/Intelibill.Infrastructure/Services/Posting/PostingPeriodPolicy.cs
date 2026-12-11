using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Services.Posting;

/// <inheritdoc cref="IPostingPeriodPolicy"/>
/// <remarks>
/// Deadlock argument:
/// <list type="bullet">
/// <item>
/// Postings acquire <c>posting_periods</c> rows strictly ascending by <c>start_date</c> (<c>FOR SHARE</c>) —
/// including any carried-forward target month <c>t &gt; m</c> — before acquiring <c>gst_return_periods</c>
/// rows (<c>status = Filed</c>, ascending by <c>period_start, return_type</c>, <c>FOR SHARE</c>).
/// </item>
/// <item>
/// GST return filing acquires covered <c>posting_periods</c> rows strictly ascending (<c>FOR UPDATE</c>) before
/// acquiring its <c>gst_return_periods</c> row (<c>FOR UPDATE</c>).
/// </item>
/// <item>
/// Posting-period reopen acquires <c>posting_periods</c> (<c>FOR UPDATE</c>) before acquiring covering filed
/// <c>gst_return_periods</c> (<c>FOR SHARE</c>).
/// </item>
/// </list>
/// Every flow locks <c>posting_periods</c> in ascending order before any <c>gst_return_periods</c> row, so no
/// lock-wait cycle can exist across postings, closes, reopens, prepares and filings.
/// </remarks>
internal sealed partial class PostingPeriodPolicy(
    ApplicationDbContext context,
    IPostingPeriodRepository periods,
    IGstReturnPeriodRepository gstReturnPeriods,
    GstReportingResolver gstResolver) : IPostingPeriodPolicy
{
    private const int MaxCarryForwardLockPasses = 4;

    public async Task<ErrorOr<IReadOnlyList<PostingPeriodLease>>> AuthorizeForWriteAsync(
        Guid shopId,
        IReadOnlyCollection<DateOnly> businessDates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(businessDates);
        RequireTransactionIfNpgsql();

        var orderedMonths = businessDates
            .Select(date => PostingPeriod.MonthOf(date).Start)
            .Distinct()
            .Order()
            .ToList();

        if (orderedMonths.Count == 0)
        {
            return Array.Empty<PostingPeriodLease>();
        }

        // Lock all requested posting months strictly ascending before touching any GST return period row.
        var lockedMonths = new List<(DateOnly Start, DateOnly End, Guid PeriodId)>(orderedMonths.Count);
        foreach (var monthStart in orderedMonths)
        {
            var locked = await LockPostingMonthForShareAsync(shopId, monthStart, cancellationToken);
            if (locked.IsError)
            {
                return locked.Errors;
            }

            lockedMonths.Add((monthStart, PostingPeriod.MonthOf(monthStart).End, locked.Value));
        }

        var gstContext = await gstResolver.ReadShopGstContextAsync(shopId, cancellationToken);
        if (gstContext is null)
        {
            return lockedMonths
                .Select(m => new PostingPeriodLease(m.PeriodId, m.Start, m.End, GstReporting.Natural(m.Start)))
                .ToList();
        }

        var leases = new List<PostingPeriodLease>(lockedMonths.Count);
        var alreadyLocked = orderedMonths.ToHashSet();
        foreach (var month in lockedMonths)
        {
            var resolved = await ResolveAndLockCarryForwardAsync(
                shopId,
                month.Start,
                gstContext,
                alreadyLocked,
                cancellationToken);
            if (resolved.IsError)
            {
                return resolved.Errors;
            }

            leases.Add(new PostingPeriodLease(month.PeriodId, month.Start, month.End, resolved.Value));
        }

        return leases;
    }

    public async Task<ErrorOr<PostingPeriodLease>> AuthorizeForWriteAsync(
        Guid shopId,
        DateOnly businessDate,
        CancellationToken cancellationToken = default)
    {
        RequireTransactionIfNpgsql();
        var (start, end) = PostingPeriod.MonthOf(businessDate);
        var locked = await LockPostingMonthForShareAsync(shopId, start, cancellationToken);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var gstContext = await gstResolver.ReadShopGstContextAsync(shopId, cancellationToken);
        if (gstContext is null)
        {
            return new PostingPeriodLease(locked.Value, start, end, GstReporting.Natural(start));
        }

        var alreadyLocked = new HashSet<DateOnly> { start };
        var reporting = await ResolveAndLockCarryForwardAsync(
            shopId,
            start,
            gstContext,
            alreadyLocked,
            cancellationToken);
        if (reporting.IsError)
        {
            return reporting.Errors;
        }

        return new PostingPeriodLease(locked.Value, start, end, reporting.Value);
    }

    public async Task<ErrorOr<Success>> AuthorizeGstCancellationAsync(
        Guid shopId,
        int returnPeriod,
        BuyerScope scope,
        CancellationToken cancellationToken = default)
    {
        RequireTransactionIfNpgsql();
        var gstContext = await gstResolver.ReadShopGstContextAsync(shopId, cancellationToken);
        if (gstContext is null)
        {
            return Result.Success;
        }

        var monthStart = new GstReturnMonth(returnPeriod).FirstDay;
        var locked = await gstReturnPeriods.LockFiledCoveringAsync(
            shopId,
            gstContext.Gstin,
            monthStart,
            cancellationToken);
        if (locked.Outcome == RowLockOutcome.TimedOut)
        {
            return Errors.GstReturn.Busy;
        }

        return GstReportingResolver.IsCoveredByFiledReturn(monthStart, scope, gstContext.History, locked.Periods)
            ? Errors.GstReturn.DocumentInFiledReturn
            : Result.Success;
    }

    private async Task<ErrorOr<GstReporting>> ResolveAndLockCarryForwardAsync(
        Guid shopId,
        DateOnly monthStart,
        GstReportingResolver.ShopGstContext gstContext,
        HashSet<DateOnly> alreadyLockedMonths,
        CancellationToken cancellationToken)
    {
        // Peek untracked first so any carried-forward posting months are share-locked ascending
        // BEFORE we share-lock filed GST return rows.
        var initialFiled = await gstResolver.ReadFiledPeriodsUntrackedAsync(
            shopId,
            gstContext.Gstin,
            monthStart,
            cancellationToken);
        var reporting = GstReportingResolver.ResolveReporting(monthStart, gstContext.History, initialFiled);

        for (var pass = 0; pass < MaxCarryForwardLockPasses; pass++)
        {
            var extraLocked = await LockTargetPostingMonthsAsync(
                shopId,
                reporting,
                alreadyLockedMonths,
                cancellationToken);
            if (extraLocked.IsError)
            {
                return extraLocked.Errors;
            }

            var filedLocked = await LockFiledGstPeriodsForShareAsync(
                shopId,
                gstContext.Gstin,
                monthStart,
                cancellationToken);
            if (filedLocked.IsError)
            {
                return filedLocked.Errors;
            }

            var verified = GstReportingResolver.ResolveReporting(monthStart, gstContext.History, filedLocked.Value);
            if (verified == reporting)
            {
                return verified;
            }

            // A concurrent IFF filing landed before we locked the target month; lock the new target month and re-verify.
            reporting = verified;
        }

        return Errors.GstReturn.Busy;
    }

    private async Task<ErrorOr<Success>> LockTargetPostingMonthsAsync(
        Guid shopId,
        GstReporting reporting,
        HashSet<DateOnly> alreadyLockedMonths,
        CancellationToken cancellationToken)
    {
        var targets = new[]
            {
                new GstReturnMonth(reporting.RegisteredBuyerPeriod).FirstDay,
                new GstReturnMonth(reporting.OtherBuyerPeriod).FirstDay,
            }
            .Where(month => !alreadyLockedMonths.Contains(month))
            .Distinct()
            .Order()
            .ToList();

        foreach (var targetMonth in targets)
        {
            var lockedTarget = await LockPostingMonthForShareAsync(shopId, targetMonth, cancellationToken);
            if (lockedTarget.IsError)
            {
                return lockedTarget.Errors;
            }

            alreadyLockedMonths.Add(targetMonth);
        }

        return Result.Success;
    }

    private async Task<ErrorOr<Guid>> LockPostingMonthForShareAsync(
        Guid shopId,
        DateOnly start,
        CancellationToken cancellationToken)
    {
        var end = PostingPeriod.MonthOf(start).End;
        PeriodRow? row;
        if (context.Database.IsNpgsql())
        {
            var previousTimeout = await ReadLockTimeoutAsync(cancellationToken);
            await context.SetLockTimeoutAsync(LockWait.Standard, cancellationToken);
            try
            {
                await periods.EnsureExistsAsync(shopId, start, end, cancellationToken);
                row = (await (
                    from persistedRow235 in context.Set<Intelibill.Domain.Entities.PostingPeriod>()
                    .AsNoTracking()
                    where ((persistedRow235.ShopId == shopId)
                        && (persistedRow235.StartDate == start))
                    select new PeriodRow
                    {

                        Id = persistedRow235.Id,
                        State = (int)persistedRow235.State

                    }

                )
                    .ForShare()
                    .ToListAsync(cancellationToken)).SingleOrDefault();
            }
            catch (Exception ex) when (IsLockTimeout(ex))
            {
                return Errors.PostingPeriod.Busy;
            }

            await RestoreLockTimeoutAsync(previousTimeout, cancellationToken);
        }
        else
        {
            await periods.EnsureExistsAsync(shopId, start, end, cancellationToken);
            var tracked = context.PostingPeriods.Local.FirstOrDefault(p => p.ShopId == shopId
                    && p.StartDate == start);
            row = tracked is not null ? new PeriodRow
            {

                Id = tracked.Id,
                State = (int)tracked.State

            }

            : await context.PostingPeriods
                .AsNoTracking()
                .Where(p => p.ShopId == shopId
                    && p.StartDate == start)
                .Select(p => new PeriodRow
                {
                    Id = p.Id,
                    State = (int)p.State
                })
                .SingleOrDefaultAsync(cancellationToken);
        }

        if (row is null)
        {
            throw new InvalidOperationException("The posting period row was not visible after it was ensured.");
        }

        return (PostingPeriodState)row.State == PostingPeriodState.Closed ? Errors.PostingPeriod.Closed(start) : row.Id;
    }

    private async Task<ErrorOr<IReadOnlyList<GstReportingResolver.FiledReturnPeriodSummary>>> LockFiledGstPeriodsForShareAsync(
        Guid shopId,
        string gstin,
        DateOnly fromMonthStart,
        CancellationToken cancellationToken)
    {
        if (!context.Database.IsNpgsql())
        {
            return (await gstResolver.ReadFiledPeriodsUntrackedAsync(shopId, gstin, fromMonthStart, cancellationToken)).ToList();
        }

        var previousTimeout = await ReadLockTimeoutAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Standard, cancellationToken);
        List<FiledPeriodRow> rows;
        try
        {
            rows = await (
                from persistedRow236 in context.Set<Intelibill.Domain.Entities.GstReturnPeriod>()
                .AsNoTracking()
                where ((((persistedRow236.ShopId == shopId)
                    && (persistedRow236.Gstin == gstin))
                    && (persistedRow236.Status == (Intelibill.Domain.Enums.GstReturnStatus)((int)GstReturnStatus.Filed)))
                    && (persistedRow236.PeriodEnd >= fromMonthStart))
                orderby persistedRow236.PeriodStart, persistedRow236.ReturnType
                select new FiledPeriodRow
                {

                    ReturnType = (int)persistedRow236.ReturnType,
                    PeriodStart = persistedRow236.PeriodStart,
                    PeriodEnd = persistedRow236.PeriodEnd

                }

            )
                .ForShare()
                .ToListAsync(cancellationToken);
        }
        catch (Exception ex) when (IsLockTimeout(ex))
        {
            return Errors.GstReturn.Busy;
        }

        await RestoreLockTimeoutAsync(previousTimeout, cancellationToken);
        return rows
            .Select(
                r => new GstReportingResolver.FiledReturnPeriodSummary((GstReturnType)r.ReturnType, r.PeriodStart, r.PeriodEnd)).ToList();
    }

    private void RequireTransactionIfNpgsql()
    {
        if (context.Database.IsNpgsql() && context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "The posting period fence requires an open transaction. The shared lock it takes on the " +
                "period is released when the transaction ends; without one it would be released at once " +
                "and a close could commit between the check and the posting.");
        }
    }

    private async Task<string> ReadLockTimeoutAsync(
        CancellationToken cancellationToken) => await context.ReadLockTimeoutAsync(cancellationToken);

    private Task<int> RestoreLockTimeoutAsync(string previousTimeout, CancellationToken cancellationToken) =>
        context.SetLocalConfigAsync("lock_timeout", previousTimeout, cancellationToken);

    private static bool IsLockTimeout(Exception ex) =>
        (ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState
        == PostgresErrorCodes.LockNotAvailable;
}
