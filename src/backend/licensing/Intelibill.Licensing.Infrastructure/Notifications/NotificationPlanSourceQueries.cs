using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Status;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Intelibill.Licensing.Infrastructure.Notifications;

/// <summary>
/// Shared SQL queries for reading effective notice-planning terms, shop bindings, trial conversion
/// exclusions, trial extension revisions, and active suspension flags inside an account-scoped transaction.
/// </summary>
internal static class NotificationPlanSourceQueries
{

    internal static Task<bool> IsAccountSuspendedAsync(
        LicensingDbContext db,
        Guid accountId,
        DateTimeOffset now,
        CancellationToken ct) =>
        db.SelectScalar(
            () => ((
        from persistedRow189 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
        .AsNoTracking()
        where (((persistedRow189.AccountId != null
            && persistedRow189.AccountId == accountId)
            && (persistedRow189.ShopId == null))
            && (persistedRow189.EffectiveAt <= now))
        select 1)).Any())
        .SingleAsync(ct);

    internal static async Task<IReadOnlyList<TermPlanSource>> ReadEffectiveTermSourcesAsync(
        LicensingDbContext db,
        SubscriptionAccessFactsReader factsReader,
        (Guid AccountId, DateTimeOffset Now) snapshot,
        (int TermPageSize, Guid[]? FilterTermIds) query,
        CancellationToken ct,
        Guid? displayActor = null)
    {
        var (accountId, now) = snapshot;
        var (termPageSize, filterTermIds) = query;
        var sources = new List<TermPlanSource>();
        Guid? after = null;
        while (true)
        {
            var ids = await ReadCandidateTermsAsync(db, accountId, now, (after, termPageSize), (filterTermIds, displayActor), ct);
            if (ids.Length == 0)
            {
                break;
            }

            sources.AddRange(await ReadTermsByIdAsync(db, factsReader, accountId, ids, now, ct));
            if (ids.Length < termPageSize)
            {
                break;
            }

            after = ids[^1];
        }
        return sources;
    }

    internal static async Task<IReadOnlyList<TermPlanSource>> ReadTermsByIdAsync(
        LicensingDbContext db,
        SubscriptionAccessFactsReader factsReader,
        Guid accountId,
        Guid[] ids,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var terms = await factsReader.ReadNoticeTermsAsync(accountId, ids, now, ct);
        var shops = await ReadTermShopsAsync(db, accountId, ids, now, ct);
        var revisions = await ReadTrialExtensionRevisionsAsync(db, accountId, ids, ct);
        return terms.Select(term => new TermPlanSource(
            term,
            revisions.GetValueOrDefault(term.TermId),
            shops[term.TermId].ToArray())).ToArray();
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private static Task<Guid[]> ReadCandidateTermsAsync(
        LicensingDbContext db,
        Guid account,
        DateTimeOffset now,
        (Guid? After, int Take) page,
        (Guid[]? Selected, Guid? DisplayActor) filter,
        CancellationToken ct)
    {
        var (after, take) = page;
        var (selected, displayActor) = filter;
        return db.Database.SqlQuery<Guid>($"""
            SELECT t.term_id AS "Value"
            FROM public.subscription_coverage_terms t
            LEFT JOIN public.subscription_term_facts f USING (account_id, term_id)
            LEFT JOIN public.trial_history h USING (account_id, term_id)
            WHERE t.account_id = {account}
              AND ({selected}::uuid[] IS NULL OR t.term_id = ANY({selected}::uuid[]))
              AND ({after}::uuid IS NULL OR t.term_id > {after})
              AND ((f.basis = 'Paid' AND (
                        t.ends_at + interval '7 days' >= {now} OR
                        ({displayActor}::uuid IS NOT NULL AND EXISTS (
                            SELECT FROM public.effective_notification_jobs j WHERE j.account_id = t.account_id
                            AND j.source_id = t.term_id AND j.scope_kind = 'Account' AND j.recipient_user_id = {displayActor}
                            AND j.threshold = 'GraceExpiry')))
                    AND NOT EXISTS (
                        SELECT FROM public.payment_fulfilments pf WHERE pf.account_id = t.account_id
                        AND pf.predecessor_term_id = t.term_id AND pf.fulfilled_at <= {now}
                        AND NOT EXISTS (SELECT FROM public.paid_fresh_starts x WHERE x.account_id = pf.account_id
                            AND x.order_id = pf.order_id AND x.kind = 'RestoredAccess')))
                OR (h.term_id IS NOT NULL AND COALESCE((
                        SELECT e.ends_at FROM public.trial_extensions e WHERE e.account_id = h.account_id
                        AND e.shop_id = h.shop_id ORDER BY revision DESC LIMIT 1), t.ends_at) > {now}
                    AND NOT EXISTS (SELECT FROM public.payment_trial_conversions x WHERE x.account_id = t.account_id
                        AND x.trial_term_id = t.term_id AND x.paid_starts_at <= {now})))
            ORDER BY t.term_id
            LIMIT {take}
            """).ToArrayAsync(ct);
    }

    internal static async Task<int> ReadTrialExtensionRevisionAsync(
        LicensingDbContext db,
        Guid accountId,
        Guid termId,
        CancellationToken ct)
    {
        var revisions = await ReadTrialExtensionRevisionsAsync(db, accountId, [termId], ct);
        return revisions.GetValueOrDefault(termId, 0);
    }

    // Evaluates term_paid_slot_intervals once per distinct candidate term instead of calling
    // shop_effective_paid_link laterally per shop, keeping large grouped rosters linear in shop count.
    private const string ReadTermShopsSql = """
        WITH assignments AS MATERIALIZED (
            SELECT t.term_id, er.shop_id, er.affiliation_request_id, a.shop_name
            FROM unnest(@term_ids) AS t(term_id)
            CROSS JOIN LATERAL public.term_effective_roster(@account_id, t.term_id, @now) er
            JOIN public.current_shop_affiliations a
                ON a.request_id = er.affiliation_request_id AND a.account_id = @account_id
            UNION
            SELECT h.term_id, h.shop_id, a.request_id AS affiliation_request_id, a.shop_name
            FROM public.trial_history h
            JOIN public.current_shop_affiliations a
                ON a.account_id = h.account_id AND a.shop_id = h.shop_id
            LEFT JOIN public.payment_trial_conversions x
                ON x.account_id = h.account_id AND x.shop_id = h.shop_id
            WHERE h.account_id = @account_id
              AND h.term_id = ANY(@term_ids)
              AND (x.paid_starts_at IS NULL OR x.paid_starts_at > @now)
            UNION
            SELECT l.term_id, l.shop_id, l.affiliation_request_id, a.shop_name
            FROM public.complimentary_grant_shops l
            JOIN public.current_shop_affiliations a
                ON a.request_id = l.affiliation_request_id AND a.account_id = l.account_id
            WHERE l.account_id = @account_id AND l.term_id = ANY(@term_ids)
        ), candidate_terms AS (
            SELECT DISTINCT p.term_id
            FROM public.payment_fulfilment_shops p
            JOIN assignments a
                ON a.shop_id = p.shop_id AND a.affiliation_request_id = p.affiliation_request_id
            WHERE p.account_id = @account_id
            UNION
            SELECT DISTINCT sa.term_id
            FROM public.shop_affiliations sa
            JOIN assignments a
                ON a.shop_id = sa.shop_id AND a.affiliation_request_id = sa.request_id
            WHERE sa.account_id = @account_id AND sa.term_id IS NOT NULL
            UNION
            SELECT DISTINCT h.term_id
            FROM public.paid_slot_handoffs h
            JOIN assignments a
                ON h.incoming_shop_id = a.shop_id AND h.incoming_affiliation_id = a.affiliation_request_id
            WHERE h.account_id = @account_id
            UNION
            SELECT DISTINCT h.term_id
            FROM public.paid_slot_handoffs h
            JOIN assignments a
                ON h.outgoing_shop_id = a.shop_id AND h.outgoing_affiliation_id = a.affiliation_request_id
            WHERE h.account_id = @account_id
        ), paid_links AS (
            SELECT DISTINCT ON (i.shop_id, i.affiliation_request_id)
                ct.term_id,
                i.shop_id,
                i.affiliation_request_id,
                CASE WHEN i.handoff_id IS NOT NULL AND i.is_final_holder THEN i.interval_starts_at
                    ELSE pfs.coverage_from END AS coverage_from,
                CASE WHEN i.is_final_holder THEN NULL::timestamptz ELSE i.interval_ends_at END AS handoff_ends_at
            FROM candidate_terms ct
            JOIN public.subscription_coverage_terms t
                ON t.account_id = @account_id AND t.term_id = ct.term_id
            LEFT JOIN public.payment_fulfilments pf
                ON pf.account_id = @account_id AND pf.term_id = ct.term_id
            CROSS JOIN LATERAL public.term_paid_slot_intervals(@account_id, ct.term_id) i
            LEFT JOIN public.payment_fulfilment_shops pfs
                ON pfs.account_id = @account_id
               AND pfs.term_id = ct.term_id
               AND pfs.shop_id = i.shop_id
               AND pfs.affiliation_request_id = i.affiliation_request_id
            WHERE NOT EXISTS (
                    SELECT FROM public.payment_fulfilments sw
                    WHERE sw.account_id = @account_id
                      AND sw.predecessor_term_id = ct.term_id
                      AND sw.plan_switch_at IS NOT NULL
                      AND sw.plan_switch_at <= @now)
              AND coalesce(pf.plan_switch_at, pf.fulfilled_at, t.starts_at) <= @now
              AND (pfs.coverage_from IS NULL OR pfs.coverage_from <= @now)
            ORDER BY i.shop_id, i.affiliation_request_id,
                CASE WHEN i.handoff_id IS NOT NULL AND i.is_final_holder
                    THEN greatest(coalesce(pf.plan_switch_at, pf.fulfilled_at, t.starts_at), i.interval_starts_at)
                    ELSE greatest(coalesce(pf.plan_switch_at, pf.fulfilled_at, t.starts_at),
                        coalesce(pfs.coverage_from, coalesce(pf.plan_switch_at, pf.fulfilled_at, t.starts_at))) END DESC,
                t.ends_at DESC
        )
        SELECT assignments.term_id, assignments.shop_id, assignments.affiliation_request_id,
            assignments.shop_name,
            EXISTS (
                SELECT FROM public.active_operational_closure_targets ct
                WHERE ct.account_id = @account_id
                  AND ct.shop_id = assignments.shop_id
                  AND ct.affiliation_request_id = assignments.affiliation_request_id
            ) AS is_closed,
            EXISTS (
                SELECT FROM public.active_operational_restrictions r
                WHERE r.account_id = @account_id
                  AND r.shop_id = assignments.shop_id
                  AND r.effective_at <= @now
            ) AS is_suspended,
            pl.coverage_from,
            pl.handoff_ends_at
        FROM assignments
        LEFT JOIN paid_links pl
            ON pl.shop_id = assignments.shop_id
           AND pl.affiliation_request_id = assignments.affiliation_request_id
           AND pl.term_id = assignments.term_id
        ORDER BY assignments.term_id, assignments.shop_id
        """;

    private static async Task<ILookup<Guid, ShopPlanSource>> ReadTermShopsAsync(
        LicensingDbContext db,
        Guid accountId,
        Guid[] termIds,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // Raw SQL reason: Dynamic SQL: ReadTermShopsSql is a fixed internal constant; account, term and time values are Npgsql parameters.
        var rows = await db.Database.SqlQueryRaw<TermShopRow>(
            ReadTermShopsSql,
            new NpgsqlParameter("account_id", NpgsqlDbType.Uuid) { Value = accountId },
            new NpgsqlParameter("term_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = termIds },
            new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = now.ToUniversalTime() })
            .ToListAsync(ct);
        return ToShopLookup(rows);
    }

    private static ILookup<Guid, ShopPlanSource> ToShopLookup(List<TermShopRow> rows) =>
        rows.ToLookup(
            row => row.TermId,
            row => new ShopPlanSource(
                row.ShopId,
                row.AffiliationRequestId,
                row.ShopName,
                row.IsClosed,
                row.IsSuspended,
                row.HandoffEndsAt?.ToUniversalTime(),
                row.CoverageFrom?.ToUniversalTime()));

    private static async Task<Dictionary<Guid, int>> ReadTrialExtensionRevisionsAsync(
        LicensingDbContext db,
        Guid accountId,
        Guid[] termIds,
        CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var rows = await db.Database.SqlQuery<TrialExtensionRevisionRow>($"""
            SELECT h.term_id, COALESCE(MAX(e.revision), 0) AS revision
            FROM public.trial_history h
            LEFT JOIN public.trial_extensions e
                ON e.account_id = h.account_id AND e.shop_id = h.shop_id
            WHERE h.account_id = {accountId} AND h.term_id = ANY({termIds})
            GROUP BY h.term_id
            """).ToListAsync(ct);
        return rows.ToDictionary(row => row.TermId, row => row.Revision);
    }

    private sealed record TermShopRow(
        Guid TermId,
        Guid ShopId,
        Guid AffiliationRequestId,
        string ShopName,
        bool IsClosed,
        bool IsSuspended,
        DateTimeOffset? HandoffEndsAt,
        DateTimeOffset? CoverageFrom);

    private sealed record TrialExtensionRevisionRow(Guid TermId, int Revision);
}
