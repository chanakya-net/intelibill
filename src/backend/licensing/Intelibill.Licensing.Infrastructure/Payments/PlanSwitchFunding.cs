using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed class PlanSwitchFunding
{
    private readonly List<Receipt> receipts;
    private readonly long carried;

    private PlanSwitchFunding(List<Receipt> receipts, long carried)
    {
        this.receipts = receipts;
        this.carried = carried;
        AmountPaise = carried + receipts.Sum(r => r.VerifiedAmount!.Value);
    }

    internal long AmountPaise { get; }

    internal static async Task<PlanSwitchFunding?> ReadAsync(
        LicensingDbContext db, Guid account, Guid term, Guid? allocationOrder, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var receipts = await db.Database.SqlQuery<Receipt>($"""
            WITH sources AS (
                SELECT f.order_id, f.attempt_id, f.manual_receipt_id, 0::bigint AS revision,
                    facts.price_paise AS base_gross, f.plan_switch_at IS NOT NULL AS switched
                FROM public.payment_fulfilments f JOIN public.subscription_term_facts facts USING (account_id, term_id)
                WHERE f.account_id={account} AND f.term_id={term}
                UNION ALL
                SELECT i.order_id, i.attempt_id, i.receipt_id, i.target_revision, null::bigint, false
                FROM public.capacity_increases i WHERE i.account_id={account} AND i.term_id={term} AND i.state='Applied'
            )
            SELECT s.base_gross, s.switched, c.confirmation_id, (c.facts->'receipt'->>'amountPaise')::bigint AS confirmed_amount,
                coalesce(v.amount_paise,m.amount_paise) AS verified_amount, a.order_id AS allocated_order, a.amount_paise AS allocated,
                EXISTS (SELECT FROM public.refund_requests r WHERE r.account_id={account} AND r.order_id=s.order_id) AS has_refund
            FROM sources s
            LEFT JOIN public.verified_payments v ON v.account_id={account} AND v.order_id=s.order_id
                AND v.attempt_id=s.attempt_id AND v.currency='INR'
            LEFT JOIN public.manual_payment_receipts m ON m.account_id={account} AND m.order_id=s.order_id
                AND m.receipt_id=s.manual_receipt_id AND m.currency='INR'
            LEFT JOIN public.payment_confirmations c ON c.account_id={account} AND c.order_id=s.order_id
                AND c.attempt_id IS NOT DISTINCT FROM s.attempt_id AND c.manual_receipt_id IS NOT DISTINCT FROM s.manual_receipt_id
                AND c.facts->'receipt'->>'currency'='INR'
            LEFT JOIN public.plan_switch_credit_allocations a ON a.account_id={account} AND a.confirmation_id=c.confirmation_id
            ORDER BY s.revision DESC
            """).ToListAsync(ct);
        if (receipts.Count == 0 || receipts.Any(r => r.ConfirmationId is null || r.VerifiedAmount is null or <= 0
            || r.ConfirmedAmount != r.VerifiedAmount || r.HasRefund || r.AllocatedOrder is not null && r.AllocatedOrder != allocationOrder))
        {
            return null;
        }

        var purchase = receipts[^1];
        if (purchase.BaseGross is not { } gross || purchase.VerifiedAmount is not { } paid
            || paid > gross || !purchase.Switched && paid != gross)
        {
            return null;
        }
        // A fulfilled switch bought its full base package with this receipt plus credit already reserved on earlier receipts.
        return new(receipts, gross - paid);
    }

    internal IEnumerable<(Guid Confirmation, long Amount)> Allocations(long credit)
    {
        var remaining = Math.Max(0, credit - carried);
        foreach (var receipt in receipts)
        {
            if (remaining == 0)
            {
                yield break;
            }

            var amount = Math.Min(remaining, receipt.VerifiedAmount!.Value);
            yield return (receipt.ConfirmationId!.Value, amount);
            remaining -= amount;
        }
    }

    internal bool HasRecordedAllocations(long credit) =>
        credit >= 0 && credit <= AmountPaise && Allocations(credit).SequenceEqual(receipts
            .Where(r => r.Allocated.HasValue).Select(r => (r.ConfirmationId!.Value, r.Allocated!.Value)));

    private sealed record Receipt(long? BaseGross, bool Switched, Guid? ConfirmationId, long? ConfirmedAmount,
        long? VerifiedAmount, Guid? AllocatedOrder, long? Allocated, bool HasRefund);
}
