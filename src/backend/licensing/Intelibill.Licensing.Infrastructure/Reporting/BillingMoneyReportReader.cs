using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// Every read goes through the restricted <c>billing_money_facts</c> entry point, which re-checks the live Billing
/// session in SQL; the runtime identity cannot read the underlying payment, refund or order rows across accounts
/// itself. Totals keep PostgreSQL's widened <c>numeric</c> sums, and the evidence fence is a digest of every selected
/// fact as of the frozen cutoff, so it changes exactly when a selected fact does.
/// </summary>
internal sealed class BillingMoneyReportReader(LicensingDbContext db) : IBillingMoneyReportReader
{
    public Task<ErrorOr<MoneySelectionRead>> ReadSelectionAsync(MoneyReportFilter filter, CancellationToken ct) =>
        GuardAsync(async () =>
        {
            // Raw SQL reason: Pending EF conversion: preserve the ordered PostgreSQL evidence digest within the existing
            // statement snapshot.
            var rows = await db.Database.SqlQuery<SelectionRow>($"""
                WITH f AS MATERIALIZED (
                    SELECT * FROM public.billing_money_facts({filter.Admin}, {filter.Session}, {filter.Account}::uuid,
                        {filter.Currency}, {filter.From}, {filter.To}, {filter.Cutoff}))
                SELECT t.fact_kind, t.status, t.count, t.amount_paise, d.fence
                FROM (SELECT md5(coalesce(string_agg(concat_ws('|', f.fact_kind, f.fact_id, f.event_at, f.status,
                        f.amount_paise, f.provenance_at, f.provenance_basis, f.expires_at), ',' ORDER BY f.fact_kind, f.fact_id),
                        '')) AS fence FROM f) d
                LEFT JOIN (SELECT f.fact_kind, f.status, count(*)::int AS count, sum(f.amount_paise) AS amount_paise
                    FROM f GROUP BY f.fact_kind, f.status) t ON true
                ORDER BY t.fact_kind, t.status
                """).ToListAsync(ct);
            MoneyTotalRow[] totals = [.. rows.Where(row => row.FactKind is not null)
                .Select(row => new MoneyTotalRow(row.FactKind!, row.Status!, row.Count!.Value, row.AmountPaise!.Value))];
            return new MoneySelectionRead(rows[0].Fence, totals);
        });

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<ErrorOr<IReadOnlyList<MoneyFactRow>>> ReadPageAsync(MoneyReportFilter filter, MoneyFactKey? after, int take,
        CancellationToken ct) =>
        GuardAsync<IReadOnlyList<MoneyFactRow>>(async () => await db.Database.SqlQuery<MoneyFactRow>($"""
            SELECT f.fact_kind, f.fact_id, f.account_id, f.order_id, f.event_at, f.status, f.amount_paise, f.currency,
                f.source, f.provenance_at, f.provenance_basis, f.order_kind, f.expires_at, f.shop_count
            FROM public.billing_money_facts({filter.Admin}, {filter.Session}, {filter.Account}::uuid, {filter.Currency},
                {filter.From}, {filter.To}, {filter.Cutoff}) f
            WHERE {after?.EventAt}::timestamptz IS NULL
               OR (f.event_at, f.fact_kind, f.fact_id) < ({after?.EventAt}::timestamptz, {after?.FactKind}::text,
                   {after?.FactId}::uuid)
            ORDER BY f.event_at DESC, f.fact_kind DESC, f.fact_id DESC
            LIMIT {take}
            """).ToListAsync(ct));

    /// <summary>The SQL entry point refused the session (ended, narrowed or in a foreign context): no money leaves.</summary>
    private static async Task<ErrorOr<T>> GuardAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return Errors.Admin.SessionEnded;
        }
    }

    private sealed record SelectionRow(string? FactKind, string? Status, int? Count, decimal? AmountPaise, string Fence);
}
