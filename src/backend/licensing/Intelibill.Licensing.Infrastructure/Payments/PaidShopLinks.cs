using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

/// <summary>
/// Writes the shop links of a paid term with the coverage each one carries. The caller holds the billing-account
/// lock; this takes each shop's coverage lock (same key as every other paid-coverage writer) in shop order before
/// it reads anything the decision depends on.
/// </summary>
internal static class PaidShopLinks
{
    /// <summary>Returns the number of links written, or null when a shop may not be covered by the term.</summary>
    internal static async Task<int?> LockShopsAndLinkAsync(LicensingDbContext db, PaidShopLinkScope scope,
        (Guid ShopId, Guid AffiliationRequestId)[] candidates, CancellationToken ct)
    {
        foreach (var shop in candidates.Select(c => c.ShopId).Distinct().Order())
        {
            // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('g' || {shop}::text, 0))", ct);
        }

        var facts = await ReadFactsAsync(db, scope, candidates, ct);
        var links = facts.Select(shop => (Shop: shop, Carried: PaidShopCoveragePolicy.Carry(scope, shop))).ToArray();
        if (links.Any(link => !PaidShopCoveragePolicy.Admits(scope, link.Shop, link.Carried)))
        {
            return null;
        }

        if (await OverlapsPaidCoverageAsync(db, scope, links, ct))
        {
            return null;
        }
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        return await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.payment_fulfilment_shops (account_id, order_id, term_id, shop_id, affiliation_request_id,
                coverage_from, slot_assignment_id, replacement_id)
            SELECT {scope.AccountId}, {scope.OrderId}, {scope.TermId}, l.shop_id, l.request_id, l.coverage_from,
                l.slot_assignment_id, l.replacement_id
            FROM unnest({links.Select(l => l.Shop.ShopId).ToArray()}, {links.Select(l => l.Shop.AffiliationRequestId).ToArray()},
                {links.Select(l => l.Carried.CoverageFrom).ToArray()}::timestamptz[],
                {links.Select(l => l.Carried.SlotAssignmentId).ToArray()}::uuid[],
                {links.Select(l => l.Carried.ReplacementId).ToArray()}::uuid[])
                AS l(shop_id, request_id, coverage_from, slot_assignment_id, replacement_id)
            """, ct);
    }

    private static async Task<bool> OverlapsPaidCoverageAsync(
        LicensingDbContext db,
        PaidShopLinkScope scope,
        (PaidShopLinkFacts Shop, CarriedShopCoverage Carried)[] links,
        CancellationToken ct)
    {
        var term = await (
            from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.SubscriptionCoverageTermRecord>()
            .AsNoTracking()
            where ((t.AccountId == scope.AccountId)
                && (t.TermId == scope.TermId))
            select new TermWindow(
                t.StartsAt,
                (DateTimeOffset)LicensingDbContext.TermEffectiveAccessEndValue(t.AccountId, t.TermId)!))
            .SingleAsync(ct);
        var starts = links
            .Select(l => PaidShopCoveragePolicy.WindowStart(term.StartsAt, l.Carried)).ToArray();
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        return await db.Database.SqlQuery<bool>(
                $"""
                            SELECT EXISTS (SELECT FROM unnest({links
            .Select(l => l.Shop.ShopId).ToArray()}, {starts}) AS w(shop_id, starts_at)
                                WHERE public.shop_has_conflicting_paid_coverage({scope.AccountId}, w.shop_id, {scope.TermId}, w.starts_at,
                                    {term.AccessEndsAt})) AS "Value"
                            """)
            .SingleAsync(ct);
    }

    private static async Task<PaidShopLinkFacts[]> ReadFactsAsync(LicensingDbContext db, PaidShopLinkScope scope,
        (Guid ShopId, Guid AffiliationRequestId)[] candidates, CancellationToken ct)
    {
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        var rows = await db.Database.SqlQuery<FactRow>($"""
            SELECT c.shop_id, c.affiliation_request_id,
                EXISTS (SELECT FROM public.checkout_order_shops s WHERE s.account_id = {scope.AccountId}
                    AND s.order_id = {scope.OrderId} AND s.shop_id = c.shop_id
                    AND s.affiliation_request_id = c.affiliation_request_id) AS in_order,
                a.request_id IS NOT NULL AS currently_affiliated,
                (a.term_id IS NULL OR EXISTS (SELECT FROM public.paid_slot_handoffs h WHERE h.account_id = a.account_id
                    AND h.term_id = a.term_id AND h.outgoing_shop_id = a.shop_id)) AS affiliation_unattached,
                EXISTS (SELECT FROM public.payment_fulfilment_shops p WHERE p.shop_id = c.shop_id
                    AND NOT EXISTS (SELECT FROM public.paid_slot_handoffs h WHERE h.account_id = p.account_id
                        AND h.term_id = p.term_id AND h.outgoing_shop_id = p.shop_id)) AS paid_elsewhere,
                EXISTS (SELECT FROM public.term_effective_roster({scope.AccountId}, {scope.PriorTermId}::uuid, NULL) er
                    WHERE er.shop_id = c.shop_id AND er.affiliation_request_id = c.affiliation_request_id) AS in_prior_roster,
                EXISTS (SELECT FROM public.trial_history h WHERE h.shop_id = c.shop_id) AS trialled,
                EXISTS (SELECT FROM public.payment_trial_conversions x WHERE x.account_id = {scope.AccountId}
                    AND x.shop_id = c.shop_id) AS converted_on_account,
                EXISTS (SELECT FROM public.payment_trial_conversions x WHERE x.account_id = {scope.AccountId}
                    AND x.shop_id = c.shop_id AND x.order_id = {scope.OrderId}) AS converted_by_order,
                link.found AS prior_link, link.coverage_from AS link_coverage_from,
                link.slot_assignment_id AS link_slot_assignment_id, link.replacement_id AS link_replacement_id,
                handoff.found AS roster_handoff, handoff.interval_starts_at AS handoff_coverage_from,
                handoff.slot_assignment_id AS handoff_slot_assignment_id
            FROM unnest({candidates.Select(c => c.ShopId).ToArray()}, {candidates.Select(c => c.AffiliationRequestId).ToArray()})
                AS c(shop_id, affiliation_request_id)
            LEFT JOIN public.current_shop_affiliations a ON a.account_id = {scope.AccountId} AND a.shop_id = c.shop_id
                AND a.request_id = c.affiliation_request_id
            LEFT JOIN LATERAL (SELECT true AS found, l.coverage_from, l.slot_assignment_id, l.replacement_id
                FROM public.payment_fulfilment_shops l WHERE l.account_id = {scope.AccountId}
                    AND l.term_id = {scope.PriorTermId}::uuid AND l.shop_id = c.shop_id) link ON true
            LEFT JOIN LATERAL (SELECT true AS found, er.interval_starts_at, er.slot_assignment_id
                FROM public.term_effective_roster({scope.AccountId}, {scope.PriorTermId}::uuid, NULL) er
                WHERE er.shop_id = c.shop_id AND er.affiliation_request_id = c.affiliation_request_id
                    AND er.handoff_id IS NOT NULL LIMIT 1) handoff ON true
            ORDER BY c.shop_id
            """).ToListAsync(ct);
        return [.. rows.Select(row => row.ToFacts())];
    }

    private sealed record TermWindow(DateTimeOffset StartsAt, DateTimeOffset AccessEndsAt);

    private sealed record FactRow(Guid ShopId, Guid AffiliationRequestId, bool InOrder, bool CurrentlyAffiliated,
        bool AffiliationUnattached, bool PaidElsewhere, bool InPriorRoster, bool Trialled, bool ConvertedOnAccount,
        bool ConvertedByOrder, bool? PriorLink, DateTimeOffset? LinkCoverageFrom, Guid? LinkSlotAssignmentId,
        Guid? LinkReplacementId, bool? RosterHandoff, DateTimeOffset? HandoffCoverageFrom, Guid? HandoffSlotAssignmentId)
    {
        internal PaidShopLinkFacts ToFacts() => new(ShopId, AffiliationRequestId, InOrder, CurrentlyAffiliated,
            AffiliationUnattached, PaidElsewhere, InPriorRoster, Trialled, ConvertedOnAccount, ConvertedByOrder,
            PriorLink == true ? new(LinkCoverageFrom, LinkSlotAssignmentId, LinkReplacementId) : null,
            RosterHandoff == true ? new(HandoffCoverageFrom, HandoffSlotAssignmentId, null) : null);
    }
}
