using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Payments;

/// <summary>
/// SQL-owned payment evidence under forced row-level security. Online sessions, events and money use the attempt
/// scope. Manual evidence uses the authorized admin receipt scope. Both write fulfilment under the account lock.
/// An attempt-scoped transaction refuses to nest and never spans a gateway call.
/// </summary>
internal sealed partial class PaymentStore(LicensingDbContext db, IEntitlementPublisher publisher, ILogger<PaymentStore> logger,
    TimeProvider sessionClock, LicensingEntitlementTransport transport, IDataProtectionProvider protection)
    : IPaymentStore, IManualPaymentStore, IPaymentReviewStore, IPaymentReviewDecisionStore
{

    public async Task<ErrorOr<T>> InAttemptScopeAsync<T>(
        Guid account,
        Guid attempt,
        bool lockAccount,
        Func<CancellationToken, Task<ErrorOr<T>>> operation,
        CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("An attempt-scoped payment transaction cannot nest.");
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.SetLocalConfigsAsync(
                    [
                    (LicensingSessionSetting.BillingAccountId, account.ToString("D")),
                    (LicensingSessionSetting.PaymentAttemptId, attempt.ToString("D"))],
                    ct);
            if (lockAccount)
            {
                await BillingAccountLock.TakeAsync(db, account, ct);
            }

            var result = await operation(ct);
            if (!result.IsError)
            {
                await transaction.CommitAsync(ct);
            }

            return result;
        }
        catch (Exception error) when (SqlState(
            error) is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation)
        {
            return Errors.Billing.PaymentStorageBusy;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or DbUpdateException { InnerException: NpgsqlException })
        {
            ct.ThrowIfCancellationRequested();
            LogUnavailable(logger, SqlState(error) ?? error.GetType().Name);
            return Errors.Billing.PaymentUnavailable;
        }
    }

    public Task UseAttemptAsync(
        Guid attempt,
        CancellationToken ct) =>
        db.SetLocalConfigAsync(LicensingSessionSetting.PaymentAttemptId, attempt.ToString("D"), ct);

    public async Task<StoredPaymentAttempt?> FindAttemptAsync(Guid account, Guid id, bool byOperation, CancellationToken ct) =>
        (await Attempts(account).Where(row => (byOperation && row.OperationKey == id) || (!byOperation && row.AttemptId == id))
            .SingleOrDefaultAsync(ct))?.ToStored();

    public async Task<StoredPaymentAttempt?> FindOrderAttemptAsync(Guid account, Guid order, CancellationToken ct) =>
        (await Attempts(account).Where(row => row.OrderId == order).SingleOrDefaultAsync(ct))?.ToStored();

    private IQueryable<AttemptRow> Attempts(Guid account) =>
        (
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentAttemptRecord>()
        .AsNoTracking()
        from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentAttemptSessionRecord>()
        .AsNoTracking()
        .Where(s => (a.AccountId == s.AccountId)
            && (a.AttemptId == s.AttemptId)).DefaultIfEmpty()
        where (a.AccountId == account)
        select new AttemptRow
        {

            AttemptId = a.AttemptId,
            AccountId = a.AccountId,
            OrderId = a.OrderId,
            OperationKey = a.OperationKey,
            ActorId = a.ActorId,
            RequestHash = a.RequestHash,
            ProviderId = a.ProviderId,
            ProviderAccountId = a.ProviderAccountId,
            Environment = a.Environment,
            ConfigurationVersion = a.ConfigurationVersion,
            AmountPaise = (long)a.AmountPaise,
            Currency = a.Currency,
            CreatedAt = a.CreatedAt,
            ProviderOrderReference = s.ProviderOrderReference,
            LauncherFlow = s.LauncherFlow

        }

    );

    public Task<bool> HasOverlappingPaymentAsync(Guid account, Guid order, CancellationToken ct) =>
        db.SelectScalar(
            () => (((
        from requested in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderShopRecord>()
        .AsNoTracking()
        from covered in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderShopRecord>()
        .AsNoTracking()
        .Where(
            covered => (requested.AccountId == covered.AccountId)
            && (requested.ShopId == covered.ShopId))
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentAttemptRecord>()
        .AsNoTracking()
        .Where(a => ((a.AccountId == covered.AccountId)
            && (a.OrderId == covered.OrderId)))
        where (((((((requested.AccountId == account)
            && (requested.OrderId == order))
            && (a.OrderId != order))
            && !((
            from i in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityIncreaseRecord>()
        .AsNoTracking()
            where ((((i.AccountId == a.AccountId)
            && (i.OrderId == a.OrderId))
            && (i.AttemptId != null
            && i.AttemptId == a.AttemptId))
            && (i.State == "Applied"))
            select 1)).Any())
            && !((
            from sr in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledCapacityReductionRecord>()
        .AsNoTracking()
            where ((((sr.AccountId == a.AccountId)
            && (sr.OrderId != null
            && sr.OrderId == a.OrderId))
            && (sr.AttemptId != null
            && sr.AttemptId == a.AttemptId))
            && (LicensingDbContext.ReductionReviewSettledValue(sr.AccountId, sr.ScheduleId) == true))
            select 1)).Any())
            && !((
            from f in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentFulfilmentRecord>()
        .AsNoTracking()
            where (f.AttemptId != null
            && f.AttemptId == a.AttemptId)
            select 1)).Any())
            && ((!((
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentEventRecord>()
        .AsNoTracking()
            where ((e.AttemptId == a.AttemptId)
            && (e.Kind == "CheckoutFailed"))
            select 1)).Any()
            || ((
            from v in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.VerifiedPaymentRecord>()
        .AsNoTracking()
            where (v.AttemptId == a.AttemptId)
            select 1)).Any())))
        select 1)).Any()
            || ((
        from requested in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderShopRecord>()
        .AsNoTracking()
        from covered in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderShopRecord>()
        .AsNoTracking()
        .Where(
            covered => (requested.AccountId == covered.AccountId)
            && (requested.ShopId == covered.ShopId))
        from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ManualPaymentReceiptRecord>()
        .AsNoTracking()
        .Where(h => ((h.AccountId == covered.AccountId)
            && (h.OrderId == covered.OrderId)))
        where (((((((requested.AccountId == account)
            && (requested.OrderId == order))
            && (h.OrderId != order))
            && !((
            from i in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityIncreaseRecord>()
        .AsNoTracking()
            where ((((i.AccountId == h.AccountId)
            && (i.OrderId == h.OrderId))
            && (i.ReceiptId != null
            && i.ReceiptId == h.ReceiptId))
            && (i.State == "Applied"))
            select 1)).Any())
            && !((
            from sr in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledCapacityReductionRecord>()
        .AsNoTracking()
            where ((((sr.AccountId == h.AccountId)
            && (sr.OrderId != null
            && sr.OrderId == h.OrderId))
            && (sr.ReceiptId != null
            && sr.ReceiptId == h.ReceiptId))
            && (LicensingDbContext.ReductionReviewSettledValue(sr.AccountId, sr.ScheduleId) == true))
            select 1)).Any())
            && (h.ReviewReason != null))
            && !((
            from f in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentFulfilmentRecord>()
        .AsNoTracking()
            where ((f.AccountId == h.AccountId)
            && (f.OrderId == h.OrderId))
            select 1)).Any())
        select 1)).Any()))
        .SingleAsync(ct);

    /// <summary>
    /// The attempt and its pending reconciliation row are written together: an attempt without the row would never be
    /// read from the provider by the background worker.
    /// </summary>
    public async Task InsertAttemptAsync(NewPaymentAttempt a, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.payment_attempts (attempt_id, account_id, order_id, operation_key, actor_id, request_hash,
                                replay_id, provider_id, provider_account_id, environment, configuration_version, amount_paise, currency,
                                snapshot_hash, created_at, selection_revision)
                            SELECT {a.AttemptId}, {a.AccountId}, {a.OrderId}, {a.OperationKey},
                                nullif(current_setting('app.billing_actor_id', true), '')::uuid, {a.RequestHash}, {a.ReplayId},
                                {a.Pin.ProviderId}, {a.Pin.ProviderAccountId}, {a.Pin.Environment}, {a.Pin.ConfigurationVersion},
                                {a.AmountPaise}, {a.Currency}, {a.SnapshotHash}, {a.CreatedAt}, {a.SelectionRevision}
                            """,
                ct);
        {
            var statementRow = CreatePendingPaymentAttemptRecordForInsertAttempt(a);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await BillingChangeVersions.OrderAsync(db, a.AccountId, a.OrderId, ct);
    }

    public async Task<bool> RecordSessionAsync(
        StoredPaymentAttempt attempt,
        CheckoutSession session,
        DateTimeOffset at,
        CancellationToken ct)
    {
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.payment_attempt_sessions (attempt_id, account_id, provider_order_reference, launcher_flow, recorded_at)
            VALUES ({attempt.AttemptId}, {attempt.AccountId}, {session.ProviderOrderReference}, {session.LauncherFlow}, {at})
            ON CONFLICT (attempt_id) DO NOTHING
            """, ct) == 1;
        if (inserted)
        {
            await BillingChangeVersions.OrderAsync(db, attempt.AccountId, attempt.OrderId, ct);
        }

        return inserted;
    }

    public async Task AppendEventAsync(
        StoredPaymentAttempt attempt,
        string kind,
        Guid? actor,
        DateTimeOffset at,
        CancellationToken ct)
    {
        {
            var statementRow = CreatePaymentEventRecordForAppendEvent(attempt, kind, actor, at);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await BillingChangeVersions.OrderAsync(db, attempt.AccountId, attempt.OrderId, ct);
    }

    public Task<bool> HasDefinitiveFailureAsync(
        Guid attempt,
        CancellationToken ct) =>
        db.Set<PaymentEventRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AttemptId == attempt
            && persistedRow.Kind == "CheckoutFailed"))
        .AnyAsync(ct);

    /// <summary>Events are ordered by their insertion sequence, so fixed clocks and equal instants stay ordered.</summary>
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<bool> IsUncertainAsync(Guid attempt, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.payment_events e WHERE e.attempt_id = {attempt}
                AND e.kind = 'VerificationRequested' AND e.sequence > coalesce((SELECT max(r.sequence)
                    FROM public.payment_events r WHERE r.attempt_id = {attempt} AND r.kind = 'ResumeConfirmed'), 0)) AS "Value"
            """).SingleAsync(ct);

    public Task<long> CountVerificationRequestsAsync(
        Guid attempt,
        CancellationToken ct) =>
        db.Set<PaymentEventRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AttemptId == attempt
            && persistedRow.Kind == "VerificationRequested")).LongCountAsync(ct);

    public Task<bool> HasVerifiedPaymentAsync(
        Guid attempt,
        CancellationToken ct) =>
        db.Set<VerifiedPaymentRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.AttemptId == attempt)
        .AnyAsync(ct);

    public async Task<PaymentStatusRow> ReadStatusAsync(Guid account, Guid order, CancellationToken ct)
    {
        var attempt = await FindOrderAttemptAsync(account, order, ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var row = await db.Database.SqlQuery<StatusRow>($"""
            SELECT EXISTS (SELECT FROM public.payment_events e WHERE e.attempt_id = {attempt?.AttemptId}
                    AND e.kind = 'VerificationRequested' AND e.sequence > coalesce((SELECT max(r.sequence)
                        FROM public.payment_events r WHERE r.attempt_id = {attempt?.AttemptId}
                            AND r.kind = 'ResumeConfirmed'), 0)) AS verification_requested,
                EXISTS (SELECT FROM public.payment_events e WHERE e.attempt_id = {attempt?.AttemptId}
                    AND e.kind = 'CheckoutFailed') AS definitively_failed,
                v.verified_at, EXISTS (SELECT FROM public.payment_events e WHERE e.attempt_id = {attempt?.AttemptId}
                    AND e.kind = 'PaidNeedsReview') AS needs_review,
                f.term_id, t.starts_at AS term_starts_at, t.ends_at AS term_ends_at,
                f.term_id IS NULL AND EXISTS (SELECT FROM public.payment_restoration_holds h
                    WHERE h.account_id = q.account_id AND h.order_id = q.order_id) AS restoration_held,
                (SELECT min(r.verified_at) FROM public.manual_payment_receipts r
                    WHERE r.account_id = q.account_id AND r.order_id = q.order_id) AS manual_verified_at
            FROM (SELECT {account} AS account_id, {order} AS order_id) q
            LEFT JOIN public.verified_payments v ON v.attempt_id = {attempt?.AttemptId}
            LEFT JOIN public.payment_fulfilments f ON f.account_id = q.account_id AND f.order_id = q.order_id
            LEFT JOIN public.subscription_coverage_terms t ON t.account_id = f.account_id AND t.term_id = f.term_id
            """).SingleAsync(ct);
        var manual = row.ManualVerifiedAt?.ToUniversalTime();
        var deliveries = await ReadRequiredDeliveriesAsync(account, order, row.TermStartsAt, ct);
        var adjustment = row.TermId is null ? null : await ReadAdjustmentAsync(account, order, ct);
        return new(
            attempt,
            row.VerificationRequested,
            row.VerifiedAt?.ToUniversalTime(),
            row.DefinitivelyFailed,
            row.NeedsReview || manual is not null && row.TermId is null,
            row.TermId,
            row.TermStartsAt?.ToUniversalTime(), row.TermEndsAt?.ToUniversalTime(), deliveries, manual, row.RestorationHeld, adjustment);
    }

    public Task<bool> HasFulfilmentAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        db.Set<PaymentFulfilmentRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OrderId == order))
        .AnyAsync(ct);

    private static string? SqlState(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment storage unavailable ({Cause}).")]
    private static partial void LogUnavailable(ILogger logger, string cause);

    private sealed record StatusRow(
        bool VerificationRequested,
        DateTimeOffset? VerifiedAt,
        bool DefinitivelyFailed,
        bool NeedsReview,
        Guid? TermId,
        DateTimeOffset? TermStartsAt, DateTimeOffset? TermEndsAt, DateTimeOffset? ManualVerifiedAt, bool RestorationHeld);

    private sealed record AttemptRow
    {
        public Guid AttemptId { get; init; }
        public Guid AccountId { get; init; }
        public Guid OrderId { get; init; }
        public Guid OperationKey { get; init; }
        public Guid ActorId { get; init; }
        public string RequestHash { get; init; } = null!;
        public string ProviderId { get; init; } = null!;
        public string ProviderAccountId { get; init; } = null!;
        public string Environment { get; init; } = null!;
        public string ConfigurationVersion { get; init; } = null!;
        public long AmountPaise { get; init; }
        public string Currency { get; init; } = null!;
        public DateTimeOffset CreatedAt { get; init; }
        public string? ProviderOrderReference { get; init; }
        public string? LauncherFlow { get; init; }

        internal StoredPaymentAttempt ToStored() =>
        new(
                AttemptId,
                AccountId,
                OrderId,
                ActorId,
                RequestHash,
                new(ProviderId, ProviderAccountId, Environment, ConfigurationVersion),
                AmountPaise,
                Currency,
                CreatedAt.ToUniversalTime(),
                ProviderOrderReference,
                LauncherFlow);
    }
}
