using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Interfaces.Repositories;

/// <summary>One bucket of carried-forward outward ledger rows for overview counts.</summary>
public sealed record CarriedForwardBucket(int ReturnPeriod, bool BuyerIsRegistered, int RowCount);

/// <summary>
/// Outcome of <see cref="IGstReturnPeriodRepository.LockForTransitionAsync"/>;
/// <see cref="Period"/> is set only when acquired.
/// </summary>
public sealed record GstReturnPeriodLock(RowLockOutcome Outcome, GstReturnPeriod? Period);

/// <summary>
/// Outcome of <see cref="IGstReturnPeriodRepository.LockFiledCoveringAsync"/>;
/// <see cref="Periods"/> is populated only when acquired.
/// </summary>
public sealed record GstReturnFiledCoveringLock(RowLockOutcome Outcome, IReadOnlyList<GstReturnPeriod> Periods);

public interface IGstReturnPeriodRepository
{
    /// <summary>Creates the period's row when missing (<c>ON CONFLICT DO NOTHING</c>); never fails on a race.</summary>
    Task EnsureExistsAsync(GstReturnPeriodKey key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates the period's row when missing, then loads it tracked under <c>FOR UPDATE</c> within
    /// <c>LockWait.Standard</c>. Requires an open transaction; on <see cref="RowLockOutcome.TimedOut"/>
    /// the transaction is aborted and must be rolled back.
    /// </summary>
    Task<GstReturnPeriodLock> LockForTransitionAsync(
        GstReturnPeriodKey key,
        CancellationToken cancellationToken = default);

    Task<GstReturnPeriod?> GetAsync(
        Guid shopId,
        string gstin,
        GstReturnType returnType,
        DateOnly periodStart,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GstReturnPeriod>> GetForFiscalYearAsync(
        Guid shopId,
        string gstin,
        int fiscalYearStart,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GstReturnPeriodEvent>> GetEventsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> periodIds,
        CancellationToken cancellationToken = default);

    Task AddEventAsync(GstReturnPeriodEvent periodEvent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks (<c>FOR SHARE</c>) all <see cref="GstReturnStatus.Filed"/> return periods of the shop's GSTIN
    /// covering <paramref name="monthStart"/>, ordered by <c>return_type, period_start</c>.
    /// </summary>
    Task<GstReturnFiledCoveringLock> LockFiledCoveringAsync(
        Guid shopId,
        string gstin,
        DateOnly monthStart,
        CancellationToken cancellationToken = default);

    /// <summary>Last day of the latest prepared or filed return of any type for the shop, or null when none is.</summary>
    Task<DateOnly?> GetLatestLockedPeriodEndAsync(Guid shopId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks (<c>FOR SHARE</c>) any row matching <paramref name="returnType"/> and <paramref name="periodStart"/>
    /// for <paramref name="shopId"/> and returns its status (missing row = <see cref="GstReturnStatus.Open"/>).
    /// </summary>
    Task<GstReturnStatus> GetStatusForShareAsync(
        Guid shopId,
        GstReturnType returnType,
        DateOnly periodStart,
        CancellationToken cancellationToken = default);

    /// <summary>Counts carried-forward outward ledger rows (<c>return_period != doc_date month</c>) in a range.</summary>
    Task<IReadOnlyList<CarriedForwardBucket>> GetCarriedForwardCountsAsync(
        Guid shopId,
        string gstin,
        GstReturnMonth fromMonth,
        GstReturnMonth toMonth,
        CancellationToken cancellationToken = default);
}
