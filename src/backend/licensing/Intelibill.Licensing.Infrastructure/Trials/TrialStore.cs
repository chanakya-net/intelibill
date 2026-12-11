using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Entitlements;
using ErrorOr;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging;

namespace Intelibill.Licensing.Infrastructure.Trials;

internal sealed partial class TrialStore(
    LicensingDbContext db,
    TimeProvider authClock,
    ILogger<TrialStore> logger,
    IEntitlementPublisher publisher) : ITrialStore
{
    public async Task<ErrorOr<ShopTrialDeliveryResultV1>> InDeliveryAsync(ShopTrialConsentV1 consent,
        TrialDeliveryProof proof, Func<TrialAffiliation?, CancellationToken, Task<ErrorOr<ShopTrialDeliveryResultV1>>> apply,
        CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            var affiliation = await UseShopAsync(consent.ShopId, ct);
            if (affiliation is { } bound)
            {
                await UseAccountAsync(bound.AccountId, ct);
                await BillingAccountLock.TakeAsync(db, bound.AccountId, ct);
                // Coverage committed while this delivery waited (a paid fulfilment) must decide eligibility.
                affiliation = await UseShopAsync(consent.ShopId, ct);
            }

            await db.AcquireHashedAdvisoryXactLockAsync('t' + consent.ShopId.ToString("D"), ct);
            if (authClock.GetUtcNow() >= proof.ExpiresAt || !await ConsumeAsync(consent, proof, ct))
            {
                return Errors.Billing.DelegationReplayed;
            }

            var result = await apply(affiliation, ct);
            if (authClock.GetUtcNow() >= proof.ExpiresAt)
            {
                return Errors.Billing.DelegationInvalid;
            }

            if (!result.IsError)
            {
                await tx.CommitAsync(ct);
            }

            return result;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            LogStorageFailure(logger, (error as PostgresException)?.SqlState ?? error.GetType().Name);
            return Errors.Billing.DelegationUnavailable;
        }
    }

    public async Task<TrialAffiliation?> UseShopAsync(Guid shop, CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.StatusShopId, shop.ToString("D"), ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        return await db.Database.SqlQuery<TrialAffiliation>(
                $"""
                        SELECT a.account_id, coalesce(a.term_id, p.term_id) AS term_id, a.applied_at
                        FROM public.current_shop_affiliations a
                        LEFT JOIN LATERAL (SELECT p.term_id FROM public.payment_fulfilment_shops p
                            WHERE p.shop_id = a.shop_id AND p.account_id = a.account_id LIMIT 1) p ON true
                        WHERE a.shop_id = {shop}
                        """)
            .SingleOrDefaultAsync(ct);
    }

    public Task UseAccountAsync(
        Guid account,
        CancellationToken ct) =>
        db.SetLocalConfigAsync(LicensingSessionSetting.BillingAccountId, account.ToString("D"), ct);

    private async Task<bool> ConsumeAsync(ShopTrialConsentV1 consent, TrialDeliveryProof proof, CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.TrialDeliveryId, proof.ReplayId.ToString("D"), ct);
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                        INSERT INTO public.shop_trial_delivery_uses (replay_id, event_id, shop_id, digest, expires_at)
                        VALUES ({proof.ReplayId}, {consent.EventId}, {consent.ShopId}, {proof.Digest}, {proof.ExpiresAt})
                        ON CONFLICT (replay_id) DO NOTHING
                        """,
                ct);
        return inserted == 1
                && authClock.GetUtcNow() < proof.ExpiresAt;
    }

    public Task<bool> HasHistoryAsync(
        Guid shop,
        CancellationToken ct) =>
        db.Set<TrialHistoryRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.ShopId == shop)
        .AnyAsync(ct);

    // The status-shop scope set by UseShopAsync lets this see the shop's paid links in every account.
    public Task<bool> HasPaidCoverageAsync(
        Guid shop,
        CancellationToken ct) =>
        db.Set<PaymentFulfilmentShopRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.ShopId == shop)
        .AnyAsync(ct);

    public Task<TrialReceipt?> ReadReceiptAsync(
        ShopTrialConsentV1 consent,
        CancellationToken ct) =>
        db.Set<ShopTrialInboxRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.ShopId == consent.ShopId
            && persistedRow.ActorId == consent.ActorId)
            && persistedRow.OperationKey == consent.Acceptance.OperationKey))
        .Select(
            persistedRow => new TrialReceipt(
            persistedRow.EventId,
            persistedRow.Digest,
            persistedRow.Status,
            persistedRow.Reason))
        .SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public async Task<IReadOnlyList<TrialInterval>> ReadOverlapsAsync(Guid account, TrialInterval interval, CancellationToken ct) =>
        await db.Database.SqlQuery<TrialInterval>($"""
            SELECT h.starts_at, least(coalesce(e.ends_at, h.ends_at), x.paid_starts_at) AS ends_at FROM public.trial_history h
            LEFT JOIN LATERAL (SELECT ends_at FROM public.trial_extensions
                WHERE shop_id = h.shop_id AND account_id = h.account_id ORDER BY revision DESC LIMIT 1) e ON true
            LEFT JOIN public.payment_trial_conversions x ON x.account_id = h.account_id AND x.shop_id = h.shop_id
            WHERE h.account_id = {account} AND h.starts_at < {interval.EndsAt}
                AND least(coalesce(e.ends_at, h.ends_at), x.paid_starts_at) > {interval.StartsAt}
            """).ToListAsync(ct);

    public async Task SaveAsync(
        ShopTrialConsentV1 consent,
        TrialDeliveryProof proof,
        ShopTrialDeliveryResultV1 result,
        TrialAffiliation? affiliation,
        TrialHistory? history,
        CancellationToken ct)
    {
        {
            var statementRow = CreateShopTrialInboxRecordForSave(consent, affiliation, history, proof, result);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        if (history is not null)
        {
            await InsertTrialAsync(history, ct);
            await publisher.PublishAsync(history.AccountId, history.ShopId, ct);
        }
    }

    private async Task InsertTrialAsync(TrialHistory trial, CancellationToken ct)
    {
        await ReferenceInsert.RunAsync(
                db,
                "subscription_coverage_terms",
                async () =>
        {
            var statementRow = CreateSubscriptionCoverageTermRecordForInsertTrial(trial);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        {
            var statementRow = CreateTrialHistoryRecordForInsertTrial(trial);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trial storage unavailable ({Cause}).")]
    private static partial void LogStorageFailure(ILogger logger, string cause);
}
