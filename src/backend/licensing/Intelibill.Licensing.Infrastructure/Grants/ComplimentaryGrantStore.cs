using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Entitlements;
using System.Data;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Grants;

/// <summary>
/// SQL-owned complimentary grant persistence under forced row-level security. Context settings are
/// transaction-local, so commit or rollback clears them before a pooled connection is reused. One transaction
/// writes the revision, grant, coverage term, receipt, named shops and any service restoration adjustment; deferrable
/// foreign keys require the grant's receipt and, for a receipt naming a payment order, its adjustment.
/// </summary>
internal sealed partial class ComplimentaryGrantStore(
    LicensingDbContext db,
    ILogger<ComplimentaryGrantStore> logger,
    IEntitlementPublisher publisher)
    : IComplimentaryGrantStore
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
            return Errors.Grant.Busy;
        }
        catch (Exception error) when (SqlState(error) is PostgresErrorCodes.UniqueViolation)
        {
            // A competing confirmation committed first; the caller previews again (or replays its own key).
            return Errors.Grant.VersionConflict;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            ct.ThrowIfCancellationRequested();
            LogUnavailable(logger, SqlState(error) ?? error.GetType().Name);
            return Errors.Grant.Unavailable;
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
            (LicensingSessionSetting.GrantAdminId, adminId.ToString("D")),
            (LicensingSessionSetting.BillingAccountId, account.ToString("D"))],
            ct);

    public Task LockAccountAsync(Guid account, CancellationToken ct) => BillingAccountLock.TakeAsync(db, account, ct);

    public async Task LockShopsAsync(IEnumerable<Guid> shops, CancellationToken ct)
    {
        foreach (var shop in shops.Distinct().Order())
        {
            // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('g' || {shop}::text, 0))", ct);
        }
    }

    public async Task<IReadOnlyList<GrantShopCoverage>> ReadShopCoverageAsync(Guid account, IReadOnlyList<GrantShopSource> shops,
        DateTimeOffset startsAt, DateTimeOffset endsAt, Guid? applyingException, CancellationToken ct)
    {
        Guid[] ids = [.. shops.Select(shop => shop.ShopId)];
        Guid[] requests = [.. shops.Select(shop => shop.AffiliationRequestId)];
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        return await db.Database.SqlQuery<GrantShopCoverage>($"""
            SELECT s.shop_id,
                EXISTS (SELECT FROM public.current_shop_affiliations a WHERE a.account_id = {account}
                    AND a.shop_id = s.shop_id AND a.request_id = s.request_id) AS affiliated,
                EXISTS (SELECT FROM public.complimentary_grant_shops l WHERE l.account_id = {account}
                    AND l.shop_id = s.shop_id AND l.starts_at < {endsAt} AND {startsAt} < l.ends_at) AS grant_overlaps,
                EXISTS (SELECT FROM public.coverage_replacement_exceptions e WHERE e.account_id = {account}
                    AND e.incoming_shop_id = s.shop_id AND e.overlap_disposition = 'CourtesyBridge'
                    AND e.state IN ('Preparing', 'Consuming', 'Aborting')
                    AND e.exception_id IS DISTINCT FROM {applyingException}::uuid
                    AND e.requested_early_start_at < {endsAt} AND {startsAt} < e.paid_cutover_at) AS courtesy_bridge_in_flight
            FROM unnest({ids}::uuid[], {requests}::uuid[]) AS s(shop_id, request_id)
            ORDER BY s.shop_id
            """).ToListAsync(ct);
    }

    public async Task<long> ReadRevisionAsync(
        Guid account,
        CancellationToken ct) =>
        await db.Set<ComplimentaryGrantScopeRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.AccountId == account)
        .Select(persistedRow => (long?)persistedRow.Revision)
        .SingleOrDefaultAsync(ct) ?? 0;

    public async Task<IReadOnlyList<GrantShopSource>> ReadShopsAsync(Guid account, Guid[] shops, CancellationToken ct) =>
        await (
        from persistedRow93 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        where ((persistedRow93.AccountId != null
            && persistedRow93.AccountId == account)
            && (persistedRow93.ShopId != null
            && (shops).Contains((System.Guid)persistedRow93.ShopId!)))
        orderby persistedRow93.ShopId
        select new GrantShopSource(
            (Guid)persistedRow93.ShopId!,
            persistedRow93.ShopName!,
            (Guid)persistedRow93.RequestId!))
        .ToListAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<Guid?> ReadPaidTermAsync(Guid account, Guid order, Guid[] shops, CancellationToken ct) =>
        db.Database.SqlQuery<Guid?>($"""
            SELECT f.term_id AS "Value" FROM public.payment_fulfilments f
            WHERE f.account_id = {account} AND f.order_id = {order} AND cardinality({shops}) = (SELECT count(*)
                FROM public.payment_fulfilment_shops p JOIN public.current_shop_affiliations a
                    ON a.account_id = p.account_id AND a.request_id = p.affiliation_request_id AND a.shop_id = p.shop_id
                WHERE p.account_id = f.account_id AND p.order_id = f.order_id AND p.shop_id = ANY({shops}))
            """).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<GrantWindow>> ReadWindowsAsync(
        Guid account,
        Guid[] shops,
        CancellationToken ct) =>
        await db.Set<ComplimentaryGrantShopRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && shops.Contains(persistedRow.ShopId)))
        .OrderBy(persistedRow => persistedRow.ShopId)
        .ThenBy(persistedRow => persistedRow.GrantId)
        .Select(
            persistedRow => new GrantWindow(
            persistedRow.ShopId,
            persistedRow.GrantId,
            persistedRow.StartsAt,
            persistedRow.EndsAt))
        .ToListAsync(ct);

    public async Task<StoredComplimentaryGrant?> ReadAsync(Guid account, Guid operationKey, CancellationToken ct)
    {
        var rows = await (
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ComplimentaryGrantReceiptRecord>()
            .AsNoTracking()
            from g in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ComplimentaryGrantRecord>()
            .AsNoTracking()
            .Where(g => ((g.GrantId == r.GrantId)
                && (g.AccountId == r.AccountId)))
            where ((r.AccountId == account)
                && (r.OperationKey == operationKey))
            select new ReceiptRow(
                g.GrantId,
                g.TermId,
                g.AccountId,
                r.OperationKey,
                r.AdminId,
                r.SessionId,
                g.StartsAt,
                g.EndsAt,
                (int)g.MemberAllowance,
                r.Reason,
                (long)r.ExpectedVersion,
                r.SourceHash,
                r.PayloadDigest,
                g.RecordedAt,
                (Guid?)r.PaymentOrderId))
            .ToListAsync(ct);
        if (rows is not [var row])
        {
            return null;
        }

        var shops = await (
            from l in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ComplimentaryGrantShopRecord>()
            .AsNoTracking()
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
            .AsNoTracking()
            .Where(a => (a.RequestId != null
                && a.RequestId == l.AffiliationRequestId))
            where (l.GrantId == row.GrantId)
            orderby l.ShopId
            select new GrantShopSource(l.ShopId, a.ShopName!, l.AffiliationRequestId))
            .ToListAsync(ct);
        var facts = new ComplimentaryGrantFacts(
                [..shops
            .Select(shop => shop.ShopId)],
                row.StartsAt.ToUniversalTime(),
                row.EndsAt.ToUniversalTime(),
                row.MemberAllowance,
                row.Reason,
                row.PaymentOrderId);
        return new StoredComplimentaryGrant(
                row.GrantId,
                row.TermId,
                row.AccountId,
                row.OperationKey,
                row.AdminId,
                row.SessionId,
                facts,
                row.ExpectedVersion,
                row.SourceHash,
                row.PayloadDigest,
                row.RecordedAt.ToUniversalTime(),
                shops);
    }

    public async Task SaveAsync(StoredComplimentaryGrant grant, CancellationToken ct)
    {
        await SaveCoreAsync(grant, ct);
        foreach (var shop in grant.Shops.OrderBy(shop => shop.ShopId))
        {
            await publisher.PublishAsync(grant.AccountId, shop.ShopId, ct);
        }
    }

    internal async Task SaveCoreAsync(StoredComplimentaryGrant grant, CancellationToken ct)
    {
        var facts = grant.Facts;
        var version = grant.ExpectedVersion + 1;
        if (grant.ExpectedVersion == 0)
        {
            var statementRow = CreateComplimentaryGrantScopeRecordForSaveCore(grant);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }
        else
        {
            await db.Set<ComplimentaryGrantScopeRecord>()
                .Where(
                    persistedRow => (persistedRow.AccountId == grant.AccountId
                    && persistedRow.Revision == grant.ExpectedVersion))
                .ExecuteUpdateAsync(
                    setters => setters
                .SetProperty(persistedRow => persistedRow.Revision, version),
                    ct);
        }

        await ReferenceInsert.RunAsync(
                db,
                "complimentary_grants",
                async () =>
        {
            var statementRow = CreateComplimentaryGrantRecordForSaveCore(grant, facts, version);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        await ReferenceInsert.RunAsync(
                db,
                "subscription_coverage_terms",
                async () =>
        {
            var statementRow = CreateSubscriptionCoverageTermRecordForSaveCore(grant, facts);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        {
            var statementRow = CreateComplimentaryGrantReceiptRecordForSaveCore(grant, facts);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        foreach (var shop in grant.Shops)
        {
            var statementRow = CreateComplimentaryGrantShopRecordForSaveCore(grant, shop, facts);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        if (facts.PaymentOrderId is { } order)
        {
            await LinkAdjustmentAsync(grant, order, ct);
        }

        await db.CheckDeferredConstraintsAsync(ct);
    }

    private async Task<int> LinkAdjustmentAsync(StoredComplimentaryGrant grant, Guid order, CancellationToken ct)
    {
        var statementRow = CreateServiceRestorationAdjustmentRecordForLinkAdjustment(grant, order);
        await using var statementWrite = await db.CreateStatementWriteAsync(ct);
        statementWrite.Add(statementRow);
        return await statementWrite.SaveChangesAsync(ct);
    }

    private sealed record ReceiptRow(Guid GrantId, Guid TermId, Guid AccountId, Guid OperationKey, Guid AdminId, Guid SessionId,
        DateTimeOffset StartsAt, DateTimeOffset EndsAt, int MemberAllowance, string Reason, long ExpectedVersion,
        string SourceHash, string PayloadDigest, DateTimeOffset RecordedAt, Guid? PaymentOrderId);

    private static string? SqlState(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Complimentary grant storage unavailable ({Cause}).")]
    private static partial void LogUnavailable(ILogger logger, string cause);
}
