using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

#pragma warning disable CA1506 // Keep the existing scoped dependencies and transaction boundary.
internal sealed partial class PaymentStore : IPaymentConfirmationStore
#pragma warning restore CA1506
{
    private static readonly JsonSerializerOptions ConfirmationJson = new(JsonSerializerDefaults.Web);

    public async Task IssueAsync(
        Guid account,
        Guid order,
        Guid? attempt,
        Guid? manualReceipt,
        DateTimeOffset issuedAt,
        CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var count = await ReferenceInsert.RunAsync(db, "payment_confirmations", () =>
        {
            var reference = BusinessReferences.Create("RCT");
            // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and
            // digest semantics.
            return db.Database.ExecuteSqlAsync($"""
                INSERT INTO public.payment_confirmations
                    (confirmation_id, account_id, order_id, attempt_id, manual_receipt_id, issued_at, facts, business_reference)
                SELECT {id}, {account}, {order}, {attempt}, {manualReceipt}, {issuedAt},
                    jsonb_set(source.snapshot, ARRAY['receipt'], (source.snapshot->'receipt') || jsonb_build_object(
                        'reference', {reference}::text, 'accountReference', b.business_reference, 'orderReference', q.business_reference,
                        'paymentReference', coalesce(v.business_reference, m.business_reference))), {reference}
                FROM public.billing_accounts b JOIN public.checkout_orders q ON q.account_id=b.id
                LEFT JOIN public.verified_payments v ON v.account_id=b.id AND v.order_id=q.order_id AND v.attempt_id={attempt}
                LEFT JOIN public.manual_payment_receipts m ON m.account_id=b.id AND m.order_id=q.order_id AND m.receipt_id={manualReceipt}
                CROSS JOIN LATERAL public.payment_confirmation_snapshot({id},b.id,q.order_id,{attempt},{manualReceipt},{issuedAt},
                    'Verification') AS source(snapshot)
                WHERE b.id={account} AND q.order_id={order}
                """, ct);
        }, ct);
        if (count != 1)
        {
            throw new InvalidOperationException("The confirmation could not be bound to its source.");
        }

        await BillingChangeVersions.OrderAsync(db, account, order, ct);
    }

    public async Task<PaymentConfirmationV1[]> ListConfirmationsAsync(Guid account, Guid order, Guid? after, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var rows = await db.Database.SqlQuery<ConfirmationAmountsRow>($"""
            SELECT (c.facts->'receipt')::text AS receipt,
                (SELECT coalesce(sum(outcome.approved_amount_paise),0)::bigint FROM public.refund_requests r
                    CROSS JOIN LATERAL public.refund_outcome(r.account_id,r.refund_request_id) outcome
                    WHERE r.account_id = c.account_id AND r.confirmation_id = c.confirmation_id)
                    + coalesce((SELECT a.amount_paise FROM public.plan_switch_credit_allocations a
                        WHERE a.account_id=c.account_id AND a.confirmation_id=c.confirmation_id), 0) AS occupied_amount_paise
            FROM public.payment_confirmations c
            WHERE c.account_id = {account} AND c.order_id = {order}
                AND ({after}::uuid IS NULL OR (c.issued_at, c.confirmation_id) > (
                    SELECT issued_at, confirmation_id FROM public.payment_confirmations
                    WHERE account_id = {account} AND order_id = {order} AND confirmation_id = {after}))
            ORDER BY c.issued_at, c.confirmation_id LIMIT {PaymentConfirmationsV1.PageSize}
            """).ToArrayAsync(ct);
        return rows.Select(row =>
        {
            var receipt = JsonSerializer.Deserialize<PaymentConfirmationV1>(row.Receipt, ConfirmationJson)!;
            return receipt with { RefundableAmountPaise = Math.Max(0, receipt.AmountPaise - row.OccupiedAmountPaise) };
        }).ToArray();
    }

    private sealed record ConfirmationAmountsRow(string Receipt, long OccupiedAmountPaise);

    public async Task<PaymentConfirmationSnapshotV1?> FindConfirmationAsync(
        Guid account,
        Guid order,
        Guid confirmation,
        CancellationToken ct)
    {
        var json = await db.Set<PaymentConfirmationRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.OrderId == order)
                && persistedRow.ConfirmationId == confirmation))
            .Select(persistedRow => persistedRow.Facts)
            .SingleOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<PaymentConfirmationSnapshotV1>(json, ConfirmationJson);
    }
}
