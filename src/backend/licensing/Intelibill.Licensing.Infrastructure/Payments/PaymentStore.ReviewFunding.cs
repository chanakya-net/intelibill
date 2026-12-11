using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Payments;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{

    public Task<PaymentReviewReferences> FindReferencesAsync(Guid account, Guid id, CancellationToken ct) =>
        (
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.UnmatchedPaymentRecord>()
        .AsNoTracking()
        from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentAttemptSessionRecord>()
        .AsNoTracking()
        .Where(
            s => ((s.AccountId == c.AccountId)
            && (c.AttemptId != null
            && s.AttemptId == c.AttemptId))).DefaultIfEmpty()
        from v in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.VerifiedPaymentRecord>()
        .AsNoTracking()
        .Where(
            v => (((((((v.AccountId == c.AccountId)
            && (v.OrderId == c.OrderId))
            && (c.AttemptId != null
            && v.AttemptId == c.AttemptId))
            && (v.ProviderId == c.ProviderId))
            && (v.ProviderAccountId == c.ReceivingAccountId))
            && (v.Environment == c.Environment))
            && (c.ProviderPaymentReference != null
            && v.ProviderPaymentReference == c.ProviderPaymentReference))).DefaultIfEmpty()
        where ((c.AccountId == account)
            && (c.CaseId == id))
        select new PaymentReviewReferences(
            s.ProviderOrderReference,
            c.ProviderOrderReference,
            c.ProviderPaymentReference,
            (long?)v.AmountPaise,
            v.Currency,
            (DateTimeOffset?)v.VerifiedAt))
        .SingleAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<ReviewFundingTime?> FindFundingAsync(Guid account, UnmatchedPayment review, CancellationToken ct) =>
        db.Database.SqlQuery<ReviewFundingTime>($"""
            SELECT CASE WHEN v.capture_time_basis = 'ProviderCapture' THEN v.captured_at ELSE c.created_at END AS earliest_capture_at,
                v.captured_at AS latest_possible_capture_at
            FROM public.unmatched_payments c JOIN public.verified_payments v
                ON v.account_id = c.account_id AND v.order_id = c.order_id AND v.attempt_id = c.attempt_id
                AND v.provider_payment_reference = c.provider_payment_reference AND v.provider_id = c.provider_id
                AND v.provider_account_id = c.receiving_account_id AND v.environment = c.environment
                AND v.configuration_version = c.configuration_version
                AND v.amount_paise = c.observed_amount_paise AND v.currency = c.observed_currency
                AND c.observed_at = GREATEST(v.verified_at, c.captured_at, c.created_at)
            WHERE c.account_id = {account} AND c.case_id = {review.CaseId}
                AND (v.capture_time_basis = 'ProviderCapture' AND v.captured_at = c.captured_at OR
                    v.capture_time_basis = 'ObservedAtVerification' AND c.captured_at IS NULL AND c.created_at <= v.captured_at)
            UNION ALL
            SELECT r.received_at, r.received_at FROM public.unmatched_payments c JOIN public.manual_payment_receipts r
                ON r.account_id = c.account_id AND r.order_id = c.order_id AND r.receipt_id = c.manual_receipt_id
                AND r.amount_paise = c.observed_amount_paise AND r.currency = c.observed_currency
                AND r.received_at = c.captured_at AND r.verified_at = c.observed_at
            WHERE c.account_id = {account} AND c.case_id = {review.CaseId}
            """).SingleOrDefaultAsync(ct);

    public Task UseReviewOrderAsync(
        Guid order,
        CancellationToken ct) => db.SetLocalConfigAsync(LicensingSessionSetting.ManualOrderId, order.ToString("D"), ct);

    public async Task UseReviewFundingAsync(UnmatchedPayment review, CancellationToken ct)
    {
        if (review.AttemptId is { } attempt)
        {
            await UseAttemptAsync(attempt, ct);
        }

        if (review.ManualReceiptId is { } receipt)
        {
            await db.SetLocalConfigsAsync(
                    [
                    (LicensingSessionSetting.ManualOrderId, review.OrderId.ToString("D")),
                    (LicensingSessionSetting.ManualReceiptId, receipt.ToString("D"))],
                    ct);
        }
    }
}
