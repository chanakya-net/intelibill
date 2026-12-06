using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class CheckoutOrderStore
{
    public async Task<CheckoutSource?> BindPlanSwitchAsync(Guid account, Guid term, CheckoutSource source, DateTimeOffset at,
        CancellationToken ct)
    {
        if (source.Prior is not { PlanVersionId: not null } prior || !await SwitchFundingAvailableAsync(account, term, at, ct))
            return null;
        return source with { Prior = prior with { SwitchAvailable = true } };
    }

    // A receipt that already has a refund request cannot contribute its value to another purchase.
    private Task<bool> SwitchFundingAvailableAsync(Guid account, Guid term, DateTimeOffset at, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            WITH paid AS (
                SELECT order_id, attempt_id, manual_receipt_id FROM public.payment_fulfilments
                WHERE account_id = {account} AND term_id = {term}
            ), funding AS (
                SELECT * FROM paid
                UNION ALL
                SELECT order_id, attempt_id, receipt_id FROM public.capacity_increases
                WHERE account_id = {account} AND term_id = {term} AND state = 'Applied'
            )
            SELECT EXISTS (SELECT FROM paid)
                AND NOT EXISTS (SELECT FROM funding f
                    WHERE NOT EXISTS (SELECT FROM public.verified_payments v WHERE v.account_id = {account}
                        AND v.order_id = f.order_id AND v.attempt_id = f.attempt_id AND v.currency = 'INR' AND v.amount_paise > 0)
                    AND NOT EXISTS (SELECT FROM public.manual_payment_receipts m WHERE m.account_id = {account}
                        AND m.order_id = f.order_id AND m.receipt_id = f.manual_receipt_id AND m.currency = 'INR' AND m.amount_paise > 0))
                AND NOT EXISTS (SELECT FROM funding f WHERE NOT EXISTS (SELECT FROM public.payment_confirmations c
                    WHERE c.account_id = {account} AND c.order_id = f.order_id
                        AND c.attempt_id IS NOT DISTINCT FROM f.attempt_id
                        AND c.manual_receipt_id IS NOT DISTINCT FROM f.manual_receipt_id))
                AND NOT EXISTS (SELECT FROM public.refund_requests r JOIN funding f USING (order_id) WHERE r.account_id = {account})
                AND NOT EXISTS (SELECT FROM public.coverage_replacements WHERE account_id = {account} AND term_id = {term}
                    AND state IN ('AwaitingConsent','Scheduled') AND expires_at > {at})
                AND NOT EXISTS (SELECT FROM public.coverage_replacement_exceptions WHERE account_id = {account} AND term_id = {term}
                    AND (state IN ('Preparing','Consuming','Aborting')
                        OR (state IN ('AwaitingConsents','ReadyForReview') AND expires_at > {at})))
                AND NOT EXISTS (SELECT FROM public.coverage_slot_assignments WHERE account_id = {account} AND term_id = {term}
                    AND state = 'AwaitingConsent' AND expires_at > {at})
                AND NOT EXISTS (SELECT FROM public.coverage_transfer_proposals p
                    WHERE p.source_account_id = {account} AND p.source_term_id = {term} AND p.state = 'Open'
                        AND (p.expires_at > {at} OR EXISTS (SELECT FROM public.coverage_transfer_approvals a
                            WHERE a.transfer_id = p.transfer_id)))
                AND NOT EXISTS (SELECT FROM public.capacity_increases WHERE account_id = {account} AND term_id = {term}
                    AND state IN ('Pending','NeedsReview')) AS "Value"
            """).SingleAsync(ct);

    // All funding orders are visible to the billing member creating the quote. The frozen capacity revision binds these
    // immutable purchases at acceptance and fulfilment, when a payment worker can read only its own checkout order.
    private Task<bool> IncreaseFixturesMatchAsync(CheckoutQuoteV1 quote, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT NOT EXISTS (SELECT FROM public.capacity_increases i
                WHERE i.account_id = {quote.AccountId} AND i.term_id = {quote.TermId} AND i.state = 'Applied'
                    AND NOT EXISTS (SELECT FROM public.checkout_orders q WHERE q.account_id = i.account_id AND q.order_id = i.order_id
                        AND (q.snapshot->>'developmentFixture')::bool = {quote.DevelopmentFixture})) AS "Value"
            """).SingleAsync(ct);

    // Replays can refer to a superseded term. Its purchased package still determines whether checkout requires an owner.
    public Task<bool> CanPurchasePlanSwitchAsync(CheckoutQuoteV1 quote, Guid actor, CancellationToken ct) =>
        quote.PlanSwitch is null ? Task.FromResult(true) : db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.billing_account_members WHERE account_id = {quote.AccountId}
                    AND merchant_user_id = {actor} AND status = 1 AND role = 1)
                OR EXISTS (SELECT FROM public.subscription_coverage_terms t
                    JOIN public.subscription_term_facts f USING (account_id, term_id)
                    LEFT JOIN LATERAL (SELECT capacity, members FROM public.capacity_increases
                        WHERE account_id = t.account_id AND term_id = t.term_id AND state = 'Applied'
                        ORDER BY target_revision DESC LIMIT 1) i ON true
                    WHERE t.account_id = {quote.AccountId} AND t.term_id = {quote.TermId}
                        AND coalesce(i.capacity,t.capacity) = {quote.Capacity}
                        AND coalesce(i.members,f.member_allowance) = {quote.MembersPerShop}) AS "Value"
            """).SingleAsync(ct);
}
