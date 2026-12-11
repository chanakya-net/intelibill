using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Payments;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{
    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    public Task RecordCaptureAsync(StoredPaymentAttempt attempt, PaymentObservation payment, string classification,
        DateTimeOffset observedAt, Guid? inboxId, CancellationToken ct) => db.Database.ExecuteSqlAsync($"""
        INSERT INTO public.unmatched_payments (case_id, account_id, order_id, attempt_id, inbox_id, classification,
            expected_amount_paise, expected_currency, observed_amount_paise, observed_currency, provider_id,
            receiving_account_id, environment, configuration_version, provider_order_reference, provider_payment_reference,
            observed_at, captured_at, created_at)
        VALUES ({Guid.NewGuid()}, {attempt.AccountId}, {attempt.OrderId}, {attempt.AttemptId}, {inboxId}, {classification},
            {attempt.AmountPaise}, {attempt.Currency}, {payment.AmountPaise}, {payment.Currency}, {payment.Pin.ProviderId},
            {payment.Pin.ProviderAccountId}, {payment.Pin.Environment}, {payment.Pin.ConfigurationVersion},
            {payment.ProviderOrderReference}, {payment.ProviderPaymentReference}, {observedAt}, {payment.CapturedAt}, {payment.CreatedAt})
        ON CONFLICT DO NOTHING
        """, ct);

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    public Task RecordManualAsync(Guid account, Guid order, ManualPaymentReceipt receipt, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.unmatched_payments (case_id, account_id, order_id, manual_receipt_id, classification,
                expected_amount_paise, expected_currency, observed_amount_paise, observed_currency, provider_id,
                receiving_account_id, environment, configuration_version, observed_at, captured_at)
            VALUES ({Guid.NewGuid()}, {account}, {order}, {receipt.ReceiptId}, {receipt.ReviewReason}, {receipt.AmountPaise},
                {receipt.Currency}, {receipt.AmountPaise}, {receipt.Currency}, 'manual', {receipt.ReceivingAccountId},
                {receipt.Environment}, {receipt.ConfigurationVersion}, {receipt.VerifiedAt}, {receipt.ReceivedAt})
            ON CONFLICT DO NOTHING
            """, ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<bool> HasCompetingFundsAsync(Guid account, Guid order, Guid? attempt, Guid? receipt, Guid? review, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT (EXISTS (SELECT FROM public.verified_payments WHERE account_id = {account} AND order_id = {order}
                    AND attempt_id IS DISTINCT FROM {attempt})
                OR EXISTS (SELECT FROM public.manual_payment_receipts WHERE account_id = {account} AND order_id = {order}
                    AND receipt_id IS DISTINCT FROM {receipt})
                OR EXISTS (SELECT FROM public.unmatched_payments c WHERE c.account_id = {account} AND c.order_id = {order}
                    AND c.case_id IS DISTINCT FROM {review} AND c.classification <> 'ReceivingPinMismatch'
                    AND (c.manual_receipt_id IS NULL OR c.manual_receipt_id IS DISTINCT FROM {receipt})
                    AND NOT EXISTS (SELECT FROM public.verified_payments v WHERE v.attempt_id = {attempt}
                        AND v.account_id = c.account_id AND v.order_id = c.order_id
                        AND v.provider_id = c.provider_id AND v.provider_account_id = c.receiving_account_id
                        AND v.environment = c.environment AND v.provider_payment_reference = c.provider_payment_reference))
                OR EXISTS (SELECT FROM public.unmatched_payments c JOIN public.payment_review_decisions d USING (account_id, case_id)
                    WHERE c.account_id = {account} AND c.order_id = {order}
                        AND c.classification = 'RestorationPending'
                        AND (c.attempt_id = {attempt} OR c.manual_receipt_id = {receipt})
                        AND d.action IN ('RecordNoAccessDecision', 'ReferForRefundReview'))) AS "Value"
            """).SingleAsync(ct);

    public Task<ErrorOr<IReadOnlyList<UnmatchedPayment>>> ListAsync(AdminSessionCaller caller, Guid account, Guid? order,
        Guid? after, CancellationToken ct) =>
        InManualScopeAsync<IReadOnlyList<UnmatchedPayment>>(caller, (account, Guid.Empty), true, false,
            async (_, token) => await ReviewCases(account, order, after).OrderBy(row => row.CaseId).Take(40).ToArrayAsync(token), ct);

    private IQueryable<UnmatchedPayment> ReviewCases(Guid account, Guid? order = null, Guid? after = null) =>
        (
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.UnmatchedPaymentRecord>()
        .AsNoTracking()
        from d in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentReviewDecisionRecord>()
        .AsNoTracking()
        .Where(d => (c.AccountId == d.AccountId)
            && (c.CaseId == d.CaseId)).DefaultIfEmpty()
        where (((c.AccountId == account)
            && (((order == null)
            || (c.OrderId == order))))
            && (((after == null)
            || (c.CaseId.CompareTo(after.GetValueOrDefault()) > 0))))
        select new UnmatchedPayment(
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!,
            default!)
        {

            CaseId = c.CaseId,
            OrderId = c.OrderId,
            AttemptId = (Guid?)c.AttemptId,
            ManualReceiptId = (Guid?)c.ManualReceiptId,
            Classification = c.Classification,
            ExpectedAmountPaise = (long)c.ExpectedAmountPaise,
            ExpectedCurrency = c.ExpectedCurrency,
            ObservedAmountPaise = (long)c.ObservedAmountPaise,
            ObservedCurrency = c.ObservedCurrency,
            ProviderId = c.ProviderId,
            ReceivingAccountId = c.ReceivingAccountId,
            Environment = c.Environment,
            ConfigurationVersion = c.ConfigurationVersion,
            ObservedAt = c.ObservedAt,
            CapturedAt = (DateTimeOffset?)c.CapturedAt,
            CreatedAt = (DateTimeOffset?)c.CreatedAt,
            InboxId = (Guid?)c.InboxId,
            Disposition = d.Disposition

        }

    );
}
