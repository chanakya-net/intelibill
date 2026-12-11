using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// Reads only through the restricted <c>finance_attention_facts</c> entry point inside the caller's repeatable-read
/// transaction. The fence hashes every currently selected unresolved row without the advancing evaluation clock so
/// unchanged pages continue while membership, state or due-state changes restart continuation.
/// </summary>
internal sealed class FinanceAttentionReader(LicensingDbContext db) : IFinanceAttentionReader
{
    public Task<ErrorOr<FinanceAttentionSelectionRead>> ReadSelectionAsync(
        FinanceAttentionFilter filter,
        CancellationToken ct) =>
        GuardAsync(async () =>
        {
            // Raw SQL reason: Pending EF conversion: preserve the ordered PostgreSQL evidence digest within the existing
            // statement snapshot.
            var rows = await db.Database.SqlQuery<SelectionRow>($"""
                WITH f AS MATERIALIZED (
                    SELECT * FROM public.finance_attention_facts(
                        {filter.Admin},
                        {filter.Session},
                        {filter.Account}::uuid,
                        {filter.Kind}::text,
                        {filter.EvaluatedAt},
                        {filter.Policy.Status},
                        {filter.Policy.Target}::interval))
                SELECT c.item_kind, c.count, d.fence
                FROM (
                    SELECT md5(coalesce(string_agg(
                        concat_ws('|', f.item_kind, f.item_id, f.source_at, f.due_at, f.status, f.detail,
                            f.amount_paise, f.currency),
                        ',' ORDER BY f.item_kind, f.item_id), '')) AS fence
                    FROM f) d
                LEFT JOIN (
                    SELECT f.item_kind, count(*)::int AS count
                    FROM f
                    GROUP BY f.item_kind) c ON true
                ORDER BY c.item_kind
                """).ToListAsync(ct);
            FinanceAttentionCountRow[] counts =
            [
                .. rows.Where(row => row.ItemKind is not null)
                    .Select(row => new FinanceAttentionCountRow(row.ItemKind!, row.Count!.Value)),
            ];
            return new FinanceAttentionSelectionRead(rows[0].Fence, counts);
        });

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<ErrorOr<IReadOnlyList<FinanceAttentionRow>>> ReadPageAsync(
        FinanceAttentionFilter filter,
        FinanceAttentionKey? after,
        int take,
        CancellationToken ct) =>
        GuardAsync<IReadOnlyList<FinanceAttentionRow>>(async () => await db.Database.SqlQuery<FinanceAttentionRow>($"""
            SELECT f.item_kind, f.item_id, f.account_id, f.order_id, f.attempt_id, f.case_id, f.refund_request_id,
                f.source_at, f.due_at, f.status, f.detail, f.amount_paise, f.currency
            FROM public.finance_attention_facts(
                {filter.Admin},
                {filter.Session},
                {filter.Account}::uuid,
                {filter.Kind}::text,
                {filter.EvaluatedAt},
                {filter.Policy.Status},
                {filter.Policy.Target}::interval) f
            WHERE {after?.SourceAt}::timestamptz IS NULL
               OR (f.source_at, f.item_kind, f.item_id) < (
                   {after?.SourceAt}::timestamptz,
                   {after?.ItemKind}::text,
                   {after?.ItemId}::uuid)
            ORDER BY f.source_at DESC, f.item_kind DESC, f.item_id DESC
            LIMIT {take}
            """).ToListAsync(ct));

    /// <summary>The SQL entry point refused the session (ended, narrowed or foreign context): no rows leave.</summary>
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

    private sealed record SelectionRow(string? ItemKind, int? Count, string Fence);
}
