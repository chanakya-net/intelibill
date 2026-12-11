using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using Intelibill.Licensing.Application.Refunds;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Refunds;

/// <summary>
/// SQL-owned refund approval evidence. Runs inside the provider admin scope transaction under forced RLS: the amount
/// row is private finance evidence, the access decision row holds only operational facts. <see cref="ApproveRefundCommandHandler"/>
/// owns the rules: it holds the account fence and then the receipt lock before the ledger and term reads it copies
/// into the rows. The database keeps one approval per receipt revision and one access decision per approval.
/// </summary>
internal sealed partial class RefundApprovalStore(LicensingDbContext db, SubscriptionAccessFactsReader reader) : IRefundApprovalStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<RefundApprovalSource?> SourceAsync(Guid account, Guid request, CancellationToken ct) =>
        (
        from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.RefundRequestRecord>()
        .AsNoTracking()
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentConfirmationRecord>()
        .AsNoTracking()
        .Where(
            c => (((c.ConfirmationId == r.ConfirmationId)
            && (c.AccountId == r.AccountId))
            && (c.OrderId == r.OrderId)))
        where ((r.AccountId == account)
            && (r.RefundRequestId == request))
        select new RefundApprovalSource(
            r.AccountId,
            r.RefundRequestId,
            r.OrderId,
            r.ConfirmationId,
            (Guid?)r.AttemptId,
            (Guid?)r.ManualReceiptId,
            (long)r.PaymentAmountPaise,
            (long)r.AmountPaise,
            r.Currency,
            r.ProviderId,
            r.ProviderAccountId,
            r.Environment,
            r.ConfigurationVersion,
            (PostgresJsonFunctions.Text(c.Facts, "terms", "refundPolicyVersion") ?? RefundApprovalRules.UnrecordedPolicy),
            ((
            from d in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.RefundAccessDecisionRecord>()
        .AsNoTracking()
            where ((d.AccountId == r.AccountId)
            && (d.RefundRequestId == r.RefundRequestId))
            select 1)).Any()))
        .SingleOrDefaultAsync(ct);

    public Task LockReceiptAsync(Guid confirmation, CancellationToken ct) => db.LockRefundReceipt(confirmation)
        .SingleAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<RefundReceiptLedger> LedgerAsync(Guid account, Guid confirmation, CancellationToken ct) =>
        db.Database.SqlQuery<RefundReceiptLedger>($"""
            SELECT coalesce(max(a.receipt_revision), 0)::bigint AS revision,
                public.refund_receipt_occupied_paise({account}, {confirmation}) AS occupied_paise
            FROM public.refund_approvals a WHERE a.account_id = {account} AND a.confirmation_id = {confirmation}
            """).SingleAsync(ct);

    public async Task<RefundAccessTarget?> TargetAsync(RefundApprovalSource source, DateTimeOffset at, CancellationToken ct)
    {
        var account = source.AccountId;
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var funded = await db.Database.SqlQuery<Guid?>(
                $"""
                            SELECT coalesce(
                                (SELECT f.term_id FROM public.payment_fulfilments f
                                    WHERE f.account_id = {account} AND f.order_id = {source.OrderId}
                                        AND (f.attempt_id = {source.AttemptId} OR f.manual_receipt_id = {source.ManualReceiptId})),
                                (SELECT i.term_id FROM public.capacity_increases i
                                    WHERE i.account_id = {account} AND i.order_id = {source.OrderId} AND i.state = 'Applied'
                                        AND (i.attempt_id = {source.AttemptId} OR i.receipt_id = {source.ManualReceiptId}))) AS "Value"
                            """)
            .SingleAsync(ct);
        if (funded is not { } term
                || await reader.ReadTermAsync(account, term, ct) is not { } row)
        {
            return null;
        }

        var shops = await db.RefundTargetShops(account, term, at)
            .AsNoTracking()
            .OrderBy(persistedRow => persistedRow.ShopId)
            .Select(
                persistedRow => new RefundTargetShop(
                (Guid)persistedRow.ShopId!,
                (Guid)persistedRow.RequestId!,
                persistedRow.ShopName!,
                (bool)persistedRow.Restricted!,
                (DateTimeOffset?)persistedRow.ScheduledRestrictionAt,
                (bool)persistedRow.Closed!,
                (DateTimeOffset?)persistedRow.CourtesyEndsAt))
            .ToArrayAsync(ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var state = await db.Database.SqlQuery<TargetState>(
                $"""
                            SELECT coalesce((SELECT max(d.term_revision) FROM public.refund_access_decisions d
                                    WHERE d.account_id = {account} AND d.term_id = {term}), 0)::bigint AS term_revision,
                                public.refund_term_committed({account}, {term}) AS committed,
                                coalesce((SELECT max(i.target_revision) FROM public.capacity_increases i
                                    WHERE i.account_id = {account} AND i.term_id = {term} AND i.state = 'Applied'), 0)::bigint AS capacity_revision
                            """)
            .SingleAsync(ct);
        return new(row, shops, state.TermRevision, state.Committed, state.CapacityRevision);
    }

    public async Task<StoredRefundApproval?> FindAsync(Guid account, Guid operationKey, CancellationToken ct)
    {
        var row = await (
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.RefundApprovalRecord>()
            .AsNoTracking()
            from d in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.RefundAccessDecisionRecord>()
            .AsNoTracking()
            .Where(d => (a.AccountId == d.AccountId)
                && (a.ApprovalId == d.ApprovalId))
            where ((a.AccountId == account)
                && (a.OperationKey == operationKey))
            select new ReceiptRow(
                a.ApprovalId,
                a.ReservationId,
                d.DecisionId,
                a.AccountId,
                a.RefundRequestId,
                a.OrderId,
                a.ConfirmationId,
                a.OperationKey,
                (long)a.AmountPaise,
                (long)a.RequestedAmountPaise,
                (long)a.PaymentAmountPaise,
                (long)a.RemainingBeforePaise,
                (long)a.RemainingAfterPaise,
                a.Currency,
                (long)a.ReceiptRevision,
                a.AdminId,
                a.MfaVerifiedAt,
                a.DecidedAt,
                a.Reason,
                a.PayloadHash,
                d.Treatment,
                (Guid?)d.TermId,
                d.Shops,
                (DateTimeOffset?)d.EffectiveAt,
                (DateTimeOffset?)d.PreviousPaidThrough,
                (DateTimeOffset?)d.PreviousAccessEndsAt,
                (DateTimeOffset?)d.NewPaidThrough,
                (DateTimeOffset?)d.NewAccessEndsAt))
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.ToReceipt(), row.PayloadHash);
    }

    /// <summary>
    /// Writes the amount, its access decision and the work that settles it in one transaction: a manual payment's
    /// decision is applied at once; an online one gets its provider refund attempt and a due refund work row, without
    /// which <c>RefundAttemptWorker</c> would never send it. False when the online payment's verified provider facts
    /// cannot be read, so the caller rolls everything back.
    /// </summary>
    public async Task<bool> SaveAsync(NewRefundApproval approval, CancellationToken ct)
    {
        var (source, receipt, access) = (approval.Source, approval.Receipt, approval.Receipt.Access);
        {
            var statementRow = CreateRefundApprovalRecordForSave(receipt, source, approval);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        {
            var statementRow = CreateRefundAccessDecisionRecordForSave(receipt, access, approval);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            await statementWrite.SaveChangesAsync(ct);
        }

        await BillingChangeVersions.OrderAsync(db, receipt.AccountId, receipt.OrderId, ct);
        if (source.AttemptId is null)
        {
            {
                var statementRow = CreateRefundApplicationRecordForSave(receipt);
                await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
                {
                    statementWrite.Add(statementRow);
                    await statementWrite.SaveChangesAsync(ct);
                }
            }

            return true;
        }

        if (await InsertAttemptAsync(receipt, access, source.AttemptId.Value, ct) != 1)
        {
            return false;
        }

        {
            var statementRow = CreateRefundWorkRecordForSave(receipt);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        return true;
    }

    /// <summary>
    /// The provider refund attempt copies the approval's pin and binds the original provider order and payment
    /// references, the term's named affiliations, the latest applied decision it follows and the applied capacity.
    /// </summary>
     // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    private Task<int> InsertAttemptAsync(
        RefundApprovalReceipt receipt,
        RefundAccessImpact access,
        Guid attempt,
        CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"""
                            INSERT INTO public.refund_attempts (reservation_id, account_id, approval_id, decision_id, refund_request_id,
                                confirmation_id, order_id, attempt_id, provider_id, provider_account_id, environment,
                                configuration_version, order_reference, payment_reference, affiliations, predecessor, capacity_revision,
                                amount_paise, currency, payment_amount_paise)
                            SELECT a.reservation_id, a.account_id, a.approval_id, {receipt.AccessDecisionId}, a.refund_request_id,
                                a.confirmation_id, a.order_id, a.attempt_id, a.provider_id, a.provider_account_id, a.environment,
                                a.configuration_version, s.provider_order_reference, v.provider_payment_reference,
                                coalesce((SELECT jsonb_object_agg(x.shop_id, x.request_id)
                                    FROM public.refund_target_shops(a.account_id, {access.TermId}, a.decided_at) x), jsonb_build_object()),
                                (SELECT d.decision_id FROM public.applied_refund_decisions d WHERE d.account_id = a.account_id
                                    AND d.term_id = {access.TermId} AND d.term_revision IS NOT NULL ORDER BY d.term_revision DESC LIMIT 1),
                                coalesce((SELECT max(i.target_revision) FROM public.capacity_increases i
                                    WHERE i.account_id = a.account_id AND i.term_id = {access.TermId} AND i.state = 'Applied'), 0),
                                a.amount_paise, a.currency, a.payment_amount_paise
                            FROM public.refund_approvals a
                            JOIN public.payment_confirmations c ON c.confirmation_id = a.confirmation_id
                                AND c.account_id = a.account_id AND c.attempt_id = a.attempt_id
                            JOIN public.verified_payments v ON v.account_id = a.account_id AND v.order_id = a.order_id
                                AND v.attempt_id = a.attempt_id
                            JOIN public.payment_attempt_sessions s ON s.account_id = a.account_id AND s.attempt_id = a.attempt_id
                            WHERE a.account_id = {receipt.AccountId} AND a.approval_id = {receipt.ApprovalId} AND a.attempt_id = {attempt}
                                AND s.provider_order_reference = c.facts->>'providerOrderReference'
                                AND v.provider_payment_reference = c.facts->>'providerPaymentReference'
                                AND (v.provider_id, v.provider_account_id, v.environment, v.configuration_version, v.amount_paise, v.currency)
                                    = (a.provider_id, a.provider_account_id, a.environment, a.configuration_version,
                                        a.payment_amount_paise, a.currency)
                            """,
            ct);

    private sealed record TargetState(long TermRevision, bool Committed, long CapacityRevision);

    private sealed record ReceiptRow(Guid ApprovalId, Guid ReservationId, Guid DecisionId, Guid AccountId,
        Guid RefundRequestId, Guid OrderId, Guid ConfirmationId, Guid OperationKey, long AmountPaise,
        long RequestedAmountPaise, long PaymentAmountPaise, long RemainingBeforePaise, long RemainingAfterPaise,
        string Currency, long ReceiptRevision, Guid AdminId, DateTimeOffset MfaVerifiedAt, DateTimeOffset DecidedAt,
        string Reason, string PayloadHash, string Treatment, Guid? TermId, string Shops, DateTimeOffset? EffectiveAt,
        DateTimeOffset? PreviousPaidThrough, DateTimeOffset? PreviousAccessEndsAt, DateTimeOffset? NewPaidThrough,
        DateTimeOffset? NewAccessEndsAt)
    {
        internal RefundApprovalReceipt ToReceipt() => new(ApprovalId, ReservationId, DecisionId, AccountId,
            RefundRequestId, OrderId, ConfirmationId, OperationKey, RefundRequestsV1.Pending, AmountPaise,
            RequestedAmountPaise, PaymentAmountPaise, RemainingBeforePaise, RemainingAfterPaise, Currency,
            ReceiptRevision, AdminId, MfaVerifiedAt.ToUniversalTime(), DecidedAt.ToUniversalTime(), Reason,
            new(Treatment, TermId, JsonSerializer.Deserialize<RefundAccessShop[]>(Shops, Json)!,
                EffectiveAt?.ToUniversalTime(), PreviousPaidThrough?.ToUniversalTime(),
                PreviousAccessEndsAt?.ToUniversalTime(), NewPaidThrough?.ToUniversalTime(),
                NewAccessEndsAt?.ToUniversalTime()));
    }
}
