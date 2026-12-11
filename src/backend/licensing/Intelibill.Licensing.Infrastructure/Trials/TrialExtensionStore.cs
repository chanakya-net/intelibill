using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Entitlements;
using System.Data;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Trials;

internal sealed partial class TrialExtensionStore(
    LicensingDbContext db,
    ILogger<TrialExtensionStore> logger,
    IEntitlementPublisher publisher)
    : ITrialExtensionStore
{
    public async Task<ErrorOr<T>> InTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            var result = await operation(ct);
            if (!result.IsError)
            {
                await transaction.CommitAsync(ct);
            }

            return result;
        }
        catch (Exception error) when (SqlState(error) is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected)
        {
            return Errors.TrialExtension.Busy;
        }
        catch (Exception error) when (SqlState(error) is PostgresErrorCodes.UniqueViolation)
        {
            return Errors.TrialExtension.VersionConflict;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            ct.ThrowIfCancellationRequested();
            LogUnavailable(logger, SqlState(error) ?? error.GetType().Name);
            return Errors.TrialExtension.Unavailable;
        }
    }

    public async Task<(AdminIdentity? Actor, AdminSession? Session)> LockProviderAsync(AdminSessionCaller caller, CancellationToken ct)
    {
        var actors = await db.Set<AdminIdentity>().Where(row => row.Id == caller.AdminId).ForShare().AsNoTracking().ToListAsync(ct);
        var session = await AdminAuthorityLocks.LockSessionAsync(db, caller, ct);
        return (actors.SingleOrDefault(), session);
    }

    public Task EnterAsync(
        Guid adminId,
        Guid account,
        CancellationToken ct) =>
        db.SetLocalConfigsAsync(
            [
            (LicensingSessionSetting.TrialExtensionAdminId, adminId.ToString("D")),
            (LicensingSessionSetting.BillingAccountId, account.ToString("D"))],
            ct);

    public Task LockAccountAsync(Guid account, CancellationToken ct) => BillingAccountLock.TakeAsync(db, account, ct);

    public Task LockTrialAsync(Guid shop, CancellationToken ct) => db.AcquireHashedAdvisoryXactLockAsync('t' + shop.ToString("D"), ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<TrialExtensionBase?> ReadBaseAsync(Guid account, Guid shop, CancellationToken ct) =>
        db.Database.SqlQuery<TrialExtensionBase>($"""
            SELECT h.term_id, coalesce(e.ends_at, h.ends_at) AS current_ends_at,
                EXISTS (SELECT FROM public.payment_trial_conversions x
                    WHERE x.account_id = h.account_id AND x.shop_id = h.shop_id) AS converted,
                EXISTS (SELECT FROM public.shop_affiliations a
                    WHERE a.account_id = h.account_id AND a.shop_id = h.shop_id AND a.term_id IS NULL) AS unpaid
            FROM public.trial_history h
            LEFT JOIN LATERAL (SELECT ends_at FROM public.trial_extensions
                WHERE shop_id = h.shop_id AND account_id = h.account_id ORDER BY revision DESC LIMIT 1) e ON true
            WHERE h.account_id = {account} AND h.shop_id = {shop}
            """).SingleOrDefaultAsync(ct);

    public async Task<long> ReadVersionAsync(Guid account, Guid shop, CancellationToken ct) =>
        await db.SelectScalar(
            () => (
        from persistedRow45 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.TrialExtensionRecord>()
        .AsNoTracking()
        where ((persistedRow45.AccountId == account)
            && (persistedRow45.ShopId == shop))
        select (long?)persistedRow45.Revision).Max())
        .SingleAsync(ct) ?? 0;

    public Task<TrialExtensionShop?> ReadShopAsync(Guid account, Guid shop, CancellationToken ct) =>
        (
        from persistedRow46 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        where ((persistedRow46.AccountId != null
            && persistedRow46.AccountId == account)
            && (persistedRow46.ShopId != null
            && persistedRow46.ShopId == shop))
        select new TrialExtensionShop(persistedRow46.ShopName!, (Guid)persistedRow46.RequestId!))
        .SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public async Task<IReadOnlyList<TrialExtensionOverlap>> ReadOverlapsAsync(Guid account, Guid shop, TrialInterval interval,
        CancellationToken ct) => await db.Database.SqlQuery<TrialExtensionOverlap>($"""
            SELECT h.shop_id, h.starts_at, least(coalesce(e.ends_at, h.ends_at), x.paid_starts_at) AS ends_at
            FROM public.trial_history h
            LEFT JOIN LATERAL (SELECT ends_at FROM public.trial_extensions
                WHERE shop_id = h.shop_id AND account_id = h.account_id ORDER BY revision DESC LIMIT 1) e ON true
            LEFT JOIN public.payment_trial_conversions x ON x.account_id = h.account_id AND x.shop_id = h.shop_id
            WHERE h.account_id = {account} AND h.shop_id <> {shop}
                AND h.starts_at < {interval.EndsAt} AND least(coalesce(e.ends_at, h.ends_at), x.paid_starts_at) > {interval.StartsAt}
            ORDER BY h.shop_id
            """).ToListAsync(ct);

    public async Task<TrialExtensionReceipt?> ReadAsync(Guid account, Guid key, CancellationToken ct)
    {
        var row = await (
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.TrialExtensionReceiptRecord>()
            .AsNoTracking()
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.TrialExtensionRecord>()
            .AsNoTracking()
            .Where(
                e => (r.ExtensionId == e.ExtensionId)
                && (r.AccountId == e.AccountId)
                && (r.ShopId == e.ShopId))
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.TrialHistoryRecord>()
            .AsNoTracking()
            .Where(
                h => (e.ShopId == h.ShopId)
                && (e.AccountId == h.AccountId)
                && (e.TermId == h.TermId))
            where ((r.AccountId == account)
                && (r.OperationKey == key))
            select new ReceiptRow(
                e.ExtensionId,
                e.AccountId,
                e.ShopId,
                e.TermId,
                h.StartsAt,
                h.EndsAt,
                e.PreviousEndsAt,
                e.EndsAt,
                (long)e.Revision,
                e.RecordedAt,
                (int)h.AccountTrialCap,
                r.AccountTrialCapReached,
                r.ShopName,
                r.OperationKey,
                r.AdminId,
                r.SessionId,
                r.Reason,
                r.ReviewReference,
                r.SourceHash,
                r.PayloadDigest))
            .SingleOrDefaultAsync(ct);
        return row?.ToReceipt();
    }

    public async Task SaveAsync(
        TrialExtensionReceipt receipt,
        DateTimeOffset previousEnd,
        DateTimeOffset newEnd,
        CancellationToken ct)
    {
        var item = receipt.Result;
        {
            var statementRow = CreateTrialExtensionRecordForSave(item, previousEnd, newEnd);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        {
            var statementRow = CreateTrialExtensionReceiptRecordForSave(item, receipt);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await publisher.PublishAsync(item.AccountId, item.ShopId, ct);
    }

    private sealed record ReceiptRow(Guid ExtensionId, Guid AccountId, Guid ShopId, Guid TermId, DateTimeOffset StartsAt,
        DateTimeOffset OriginalEndsAt, DateTimeOffset PreviousEndsAt, DateTimeOffset EndsAt, long Revision,
        DateTimeOffset RecordedAt, int AccountTrialCap, bool AccountTrialCapReached, string ShopName, Guid OperationKey,
        Guid AdminId, Guid SessionId, string Reason, string ReviewReference, string SourceHash, string PayloadDigest)
    {
        internal TrialExtensionReceipt ToReceipt() => new(
            new TrialExtensionResultV1(AccountId, ShopId, ShopName, TermId, ComplimentaryGrantFacts.Format(StartsAt),
                ComplimentaryGrantFacts.Format(OriginalEndsAt), ComplimentaryGrantFacts.Format(PreviousEndsAt),
                ComplimentaryGrantFacts.Format(EndsAt), Reason, ReviewReference, Revision - 1, Revision, SourceHash,
                RecordedAt.ToUniversalTime(), AccountTrialCap, AccountTrialCapReached, OperationKey, ExtensionId),
            AdminId, SessionId, PayloadDigest);
    }

    private static string? SqlState(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trial extension storage unavailable ({Cause}).")]
    private static partial void LogUnavailable(ILogger logger, string cause);
}
