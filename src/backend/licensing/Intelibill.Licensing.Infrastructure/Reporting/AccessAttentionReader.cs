using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// Reads only through the restricted <c>access_attention_facts</c> entry point inside the caller's repeatable-read
/// transaction. The fence hashes visible rows only (excluding the advancing evaluation clock) so hidden changes or
/// mere passage of time do not break continuation while crossed boundaries or relevant receipts force a restart.
/// </summary>
internal sealed class AccessAttentionReader(LicensingDbContext db) : IAccessAttentionReader
{
    public Task<ErrorOr<AccessAttentionSelectionRead>> ReadSelectionAsync(
        AccessAttentionFilter filter,
        CancellationToken ct) =>
        GuardAsync(async () =>
        {
            // Raw SQL reason: Pending EF conversion: preserve the ordered PostgreSQL evidence digest within the existing
            // statement snapshot.
            var rows = await db.Database.SqlQuery<SelectionRow>($"""
                WITH f AS MATERIALIZED (
                    SELECT * FROM public.access_attention_facts(
                        {filter.Admin},
                        {filter.Session},
                        {filter.Account}::uuid,
                        {filter.Kind}::text,
                        {filter.ItemId}::uuid,
                        {filter.EvaluatedAt},
                        {filter.EndingWithinMinutes}::integer,
                        {filter.AckAgeMinutes}::integer))
                SELECT c.item_kind, c.count, d.fence
                FROM (
                    SELECT md5(coalesce(string_agg(
                        concat_ws('|',
                            f.item_kind, f.sub_kind, f.item_id, f.account_id, f.shop_id, f.affiliation_id,
                            f.term_id, f.source_at, f.expires_at, f.status, f.detail, f.actor_guidance,
                            f.saved_state, f.saved_account_revision, f.saved_shop_revision,
                            f.applied_account_revision, f.applied_shop_revision, f.merchant_applied_at,
                            f.outbox_status, f.failure_code, f.attempts, f.generation,
                            f.device_observation_state, f.outstanding_permits, f.known_permit_end,
                            f.action_kind, f.action_shop_id, f.case_id),
                        ',' ORDER BY
                            f.source_at DESC,
                            f.item_kind DESC,
                            f.sub_kind DESC,
                            f.item_id DESC,
                            coalesce(f.shop_id, '00000000-0000-0000-0000-000000000000'::uuid) DESC,
                            coalesce(f.affiliation_id, '00000000-0000-0000-0000-000000000000'::uuid) DESC),
                        '')) AS fence
                    FROM f) d
                LEFT JOIN (
                    SELECT f.item_kind, count(*)::int AS count
                    FROM f
                    GROUP BY f.item_kind) c ON true
                ORDER BY c.item_kind
                """).ToListAsync(ct);
            AccessAttentionCountRow[] counts =
            [
                .. rows.Where(row => row.ItemKind is not null)
                    .Select(row => new AccessAttentionCountRow(row.ItemKind!, row.Count!.Value)),
            ];
            return new AccessAttentionSelectionRead(rows[0].Fence, counts);
        });

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<ErrorOr<IReadOnlyList<AccessAttentionRow>>> ReadPageAsync(
        AccessAttentionFilter filter,
        AccessAttentionKey? after,
        int take,
        CancellationToken ct) =>
        GuardAsync<IReadOnlyList<AccessAttentionRow>>(async () => await db.Database.SqlQuery<AccessAttentionRow>($"""
            SELECT
                f.item_kind, f.sub_kind, f.item_id, f.account_id, f.shop_id, f.affiliation_id, f.term_id,
                f.exception_id, f.transfer_id, f.case_id, f.recovery_id, f.affected_shop_count,
                f.source_at, f.expires_at, f.status, f.detail, f.actor_guidance,
                f.saved_state, f.saved_account_revision, f.saved_shop_revision, f.saved_at,
                f.applied_account_revision, f.applied_shop_revision, f.merchant_applied_at,
                f.event_id, f.message_kind, f.outbox_status, f.failure_code, f.attempts, f.generation,
                f.device_observation_state, f.observed_devices, f.outstanding_permits, f.known_permit_end,
                f.last_contact_at, f.last_synchronized_at, f.last_permit_issued_at, f.authority_verified_at,
                f.permit_account_revision, f.permit_shop_revision, f.disconnected_queues,
                f.recovery_reason, f.recovery_verification,
                f.action_kind, f.action_shop_id, f.action_focus
            FROM public.access_attention_facts(
                {filter.Admin},
                {filter.Session},
                {filter.Account}::uuid,
                {filter.Kind}::text,
                {filter.ItemId}::uuid,
                {filter.EvaluatedAt},
                {filter.EndingWithinMinutes}::integer,
                {filter.AckAgeMinutes}::integer) f
            WHERE {after?.SourceAt}::timestamptz IS NULL
               OR (
                   f.source_at,
                   f.item_kind,
                   f.sub_kind,
                   f.item_id,
                   coalesce(f.shop_id, '00000000-0000-0000-0000-000000000000'::uuid),
                   coalesce(f.affiliation_id, '00000000-0000-0000-0000-000000000000'::uuid)
               ) < (
                   {after?.SourceAt}::timestamptz,
                   {after?.ItemKind}::text,
                   {after?.SubKind}::text,
                   {after?.ItemId}::uuid,
                   {after?.ShopId}::uuid,
                   {after?.AffiliationId}::uuid)
            ORDER BY
                f.source_at DESC,
                f.item_kind DESC,
                f.sub_kind DESC,
                f.item_id DESC,
                coalesce(f.shop_id, '00000000-0000-0000-0000-000000000000'::uuid) DESC,
                coalesce(f.affiliation_id, '00000000-0000-0000-0000-000000000000'::uuid) DESC
            LIMIT {take}
            """).ToListAsync(ct));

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
