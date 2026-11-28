using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// Every read goes through the restricted <c>billing_money_*</c> entry points, which re-check the live Billing session
/// in SQL; the runtime identity cannot read the underlying payment, refund or order rows across accounts itself.
/// </summary>
internal sealed class BillingMoneyReportReader(LicensingDbContext db) : IBillingMoneyReportReader
{
    public Task<string> ReadFenceAsync(MoneyReportFilter filter, CancellationToken ct) =>
        db.Database.SqlQuery<string>($"""
            SELECT public.billing_money_fence({filter.Admin}, {filter.Session}, {filter.Account}::uuid, {filter.Currency},
                {filter.Cutoff}) AS "Value"
            """).SingleAsync(ct);

    public async Task<IReadOnlyList<MoneyTotalRow>> ReadTotalsAsync(MoneyReportFilter filter, CancellationToken ct) =>
        await db.Database.SqlQuery<MoneyTotalRow>($"""
            SELECT f.fact_kind, f.status, count(*)::int AS count, sum(f.amount_paise)::bigint AS amount_paise
            FROM public.billing_money_facts({filter.Admin}, {filter.Session}, {filter.Account}::uuid, {filter.Currency},
                {filter.From}, {filter.To}, {filter.Cutoff}) f
            GROUP BY f.fact_kind, f.status
            ORDER BY f.fact_kind, f.status
            """).ToListAsync(ct);

    public async Task<IReadOnlyList<MoneyFactRow>> ReadPageAsync(MoneyReportFilter filter, MoneyFactKey? after, int take,
        CancellationToken ct) =>
        await db.Database.SqlQuery<MoneyFactRow>($"""
            SELECT f.fact_kind, f.fact_id, f.account_id, f.order_id, f.event_at, f.status, f.amount_paise, f.currency,
                f.source, f.provenance_at, f.provenance_basis, f.order_kind, f.expires_at, f.shop_count
            FROM public.billing_money_facts({filter.Admin}, {filter.Session}, {filter.Account}::uuid, {filter.Currency},
                {filter.From}, {filter.To}, {filter.Cutoff}) f
            WHERE {after?.EventAt}::timestamptz IS NULL
               OR (f.event_at, f.fact_kind, f.fact_id) < ({after?.EventAt}::timestamptz, {after?.FactKind}::text,
                   {after?.FactId}::uuid)
            ORDER BY f.event_at DESC, f.fact_kind DESC, f.fact_id DESC
            LIMIT {take}
            """).ToListAsync(ct);
}
