using Intelibill.Licensing.Application.Payments;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{
    // Value carried into the predecessor has already reduced the refundable balance of its original receipt.
    // Allocate any remaining credit against the predecessor's most recent cash payments first.
    private async Task<bool> RecordSwitchCreditsAsync(PaymentFulfilment fulfilment, long credit, CancellationToken ct)
    {
        var prior = fulfilment.Renewal!.PredecessorTermId;
        var account = fulfilment.AccountId;
        var funding = await db.Database.SqlQuery<SwitchFunding>($"""
            WITH sources AS (
                SELECT f.order_id, f.attempt_id, f.manual_receipt_id, 0::bigint AS revision, facts.price_paise AS base_gross
                FROM public.payment_fulfilments f JOIN public.subscription_term_facts facts USING (account_id, term_id)
                WHERE f.account_id={account} AND f.term_id={prior}
                UNION ALL
                SELECT i.order_id, i.attempt_id, i.receipt_id, i.target_revision, null::bigint
                FROM public.capacity_increases i WHERE i.account_id={account} AND i.term_id={prior} AND i.state='Applied'
            )
            SELECT c.confirmation_id, (c.facts->'receipt'->>'amountPaise')::bigint AS amount, s.base_gross
            FROM sources s LEFT JOIN public.payment_confirmations c ON c.account_id={account} AND c.order_id=s.order_id
                AND c.attempt_id IS NOT DISTINCT FROM s.attempt_id AND c.manual_receipt_id IS NOT DISTINCT FROM s.manual_receipt_id
            ORDER BY s.revision DESC
            """).ToListAsync(ct);
        if (funding.Count == 0 || funding.Any(s => s.ConfirmationId is null || s.Amount is null or <= 0)
            || funding[^1] is not { BaseGross: { } gross, Amount: { } baseAmount } || baseAmount > gross)
            return false;
        var remaining = Math.Max(0, credit - (gross - baseAmount));
        foreach (var receipt in funding)
        {
            if (remaining == 0)
                break;
            var allocated = Math.Min(receipt.Amount!.Value, remaining);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO public.plan_switch_credit_allocations (account_id, order_id, confirmation_id, amount_paise)
                VALUES ({account}, {fulfilment.OrderId}, {receipt.ConfirmationId}, {allocated})
                """, ct);
            remaining -= allocated;
        }
        return remaining == 0;
    }

    private sealed record SwitchFunding(Guid? ConfirmationId, long? Amount, long? BaseGross);
}
