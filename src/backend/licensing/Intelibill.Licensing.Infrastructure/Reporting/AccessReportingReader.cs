using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>
/// Bounded, account-scoped reads over licensing-owned facts. Current observations and closures are bound to the
/// shop's exact current affiliation, so evidence gathered under an earlier account never appears here.
/// </summary>
internal sealed partial class AccessReportingReader(LicensingDbContext db) : IAccessReportingReader
{
    public async Task<bool> AccountExistsAsync(Guid account, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT set_config('app.restriction_account_id', {account.ToString("D")}, true)
            """, ct);
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.billing_accounts WHERE id = {account}) AS "Value"
            """).SingleAsync(ct);
    }

    public async Task<ReportingRoster?> ReadRosterAsync(Guid account, Guid? shop, Guid? afterShop, int take, CancellationToken ct)
    {
        var shops = await db.Database.SqlQuery<RosterShop>($"""
            SELECT shop_id, shop_name, request_id AS affiliation_id FROM public.current_shop_affiliations
            WHERE account_id = {account} AND ({shop}::uuid IS NULL OR shop_id = {shop}::uuid)
                AND ({afterShop}::uuid IS NULL OR shop_id > {afterShop}::uuid)
            ORDER BY shop_id LIMIT {take}
            """).ToListAsync(ct);
        if (shop is not null && afterShop is null && shops.Count == 0) return null;
        var fingerprint = await db.Database.SqlQuery<string>($"""
            SELECT md5(coalesce(string_agg(shop_id::text || ':' || request_id::text, ',' ORDER BY shop_id), '')) AS "Value"
            FROM public.current_shop_affiliations
            WHERE account_id = {account} AND ({shop}::uuid IS NULL OR shop_id = {shop}::uuid)
            """).SingleAsync(ct);
        return new(shops, fingerprint);
    }

    public async Task<IReadOnlyList<RestrictionRow>> ReadRestrictionsAsync(Guid account, Guid[] shops, CancellationToken ct) =>
        await db.Database.SqlQuery<RestrictionRow>($"""
            SELECT r.id, r.shop_id, r.mode, r.version, r.recorded_at, r.effective_at
            FROM public.operational_restrictions r
            WHERE r.account_id = {account} AND (r.shop_id IS NULL OR r.shop_id = ANY({shops}))
                AND NOT EXISTS (SELECT FROM public.operational_restriction_releases l WHERE l.restriction_id = r.id)
            ORDER BY r.effective_at, r.id
            """).ToListAsync(ct);

    public Task<Guid?[]> ReadBlockedScopesAsync(Guid account, Guid[] shops, DateTimeOffset at, CancellationToken ct) =>
        db.Database.SqlQuery<Guid?>($"""
            SELECT DISTINCT r.shop_id AS "Value" FROM public.active_operational_restrictions r
            WHERE r.account_id = {account} AND (r.shop_id IS NULL OR r.shop_id = ANY({shops})) AND r.effective_at <= {at}
            """).ToArrayAsync(ct);

    public Task<TermDecisionRow[]> ReadAgreementDecisionsAsync(Guid account, Guid[] terms, CancellationToken ct) =>
        db.Database.SqlQuery<TermDecisionRow>($"""
            SELECT DISTINCT ON (term_id, source) term_id, source, id, revision FROM (
                SELECT term_id, 'trial-extension' AS source, extension_id AS id, revision FROM public.trial_extensions
                WHERE account_id = {account} AND term_id = ANY({terms})
                UNION ALL SELECT term_id, 'capacity-target', consume_event, target_revision FROM public.capacity_increases
                WHERE account_id = {account} AND term_id = ANY({terms}) AND state = 'Applied'
                UNION ALL SELECT term_id, 'scheduled-change', change_id, revision FROM public.scheduled_subscription_changes
                WHERE account_id = {account} AND term_id = ANY({terms})
                UNION ALL SELECT term_id, 'refund-term', decision_id, term_revision FROM public.applied_refund_decisions
                WHERE account_id = {account} AND term_id = ANY({terms}) AND term_revision IS NOT NULL
                UNION ALL SELECT term_id, 'trial-policy', event_id, policy_revision FROM public.trial_history
                WHERE account_id = {account} AND term_id = ANY({terms})
                UNION ALL SELECT transfer_id, 'transfer-authority', transfer_id, authority_revision FROM public.coverage_transfer_bindings
                WHERE destination_account_id = {account} AND transfer_id = ANY({terms})
                UNION ALL SELECT term_id, 'grant', grant_id, granted_version FROM public.complimentary_grants
                WHERE account_id = {account} AND term_id = ANY({terms})
            ) decisions ORDER BY term_id, source, revision DESC
            """).ToArrayAsync(ct);

    public async Task<IReadOnlyList<ClosureRow>> ReadClosuresAsync(Guid account, Guid[] shops, CancellationToken ct) =>
        await db.Database.SqlQuery<ClosureRow>($"""
            SELECT t.shop_id, t.closure_id, c.recorded_at AS closed_at, c.shop_id IS NULL AS account_scope
            FROM public.active_operational_closure_targets t
            JOIN public.operational_closures c ON c.id = t.closure_id AND c.account_id = t.account_id
            JOIN public.current_shop_affiliations a ON a.account_id = t.account_id AND a.shop_id = t.shop_id
                AND a.request_id = t.affiliation_request_id
            WHERE t.account_id = {account} AND t.shop_id = ANY({shops})
            ORDER BY c.recorded_at DESC, t.closure_id
            """).ToListAsync(ct);

    public async Task<DateTimeOffset?> ReadAccountClosedAtAsync(Guid account, CancellationToken ct) =>
        await db.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT max(c.recorded_at) AS "Value"
            FROM public.active_operational_closure_targets t
            JOIN public.operational_closures c ON c.id = t.closure_id AND c.account_id = t.account_id
            JOIN public.current_shop_affiliations a ON a.account_id = t.account_id AND a.shop_id = t.shop_id
                AND a.request_id = t.affiliation_request_id
            WHERE t.account_id = {account} AND c.shop_id IS NULL
            """).SingleAsync(ct);

    /// <summary>Counts and maxima cover every bound observation for the selected shops, not one page of devices.</summary>
    public async Task<IReadOnlyList<DeviceWindowRow>> ReadDevicesAsync(Guid account, Guid[] shops, DateTimeOffset at,
        CancellationToken ct) =>
        await db.Database.SqlQuery<DeviceWindowRow>($"""
            WITH bound AS (
                SELECT o.* FROM public.offline_device_observations o
                JOIN public.current_shop_affiliations a ON a.account_id = o.account_id AND a.shop_id = o.shop_id
                    AND a.request_id = o.affiliation_request_id
                WHERE o.account_id = {account} AND o.shop_id = ANY({shops})
            ), per_shop AS (
                SELECT shop_id, count(DISTINCT device_ref)::int AS devices,
                    (count(*) FILTER (WHERE valid_until > {at}))::int AS outstanding_permits,
                    max(valid_until) AS known_permit_end, max(observed_at) AS last_contact_at,
                    max(observed_at) FILTER (WHERE observation = 'OfflineSync') AS last_synchronized_at,
                    max(observed_at) FILTER (WHERE observation = 'PermitIssued') AS last_permit_issued_at
                FROM bound GROUP BY shop_id
            )
            SELECT s.shop_id, s.devices, s.outstanding_permits, s.known_permit_end, s.last_contact_at,
                s.last_synchronized_at, s.last_permit_issued_at, deciding.authority_verified_at,
                deciding.account_revision, deciding.shop_revision
            FROM per_shop s
            LEFT JOIN LATERAL (
                SELECT b.authority_verified_at, b.account_revision, b.shop_revision FROM bound b
                WHERE b.shop_id = s.shop_id AND b.valid_until = s.known_permit_end
                ORDER BY b.observed_at DESC, b.event_id LIMIT 1
            ) deciding ON true
            ORDER BY s.shop_id
            """).ToListAsync(ct);
}
