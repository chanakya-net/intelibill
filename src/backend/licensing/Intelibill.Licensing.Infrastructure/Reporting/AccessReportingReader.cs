using Intelibill.Shared.Web.Persistence;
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
        await db.SetLocalConfigAsync(LicensingSessionSetting.RestrictionAccountId, account.ToString("D"), ct);
        return await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccount>()
            .AnyAsync(row => row.Id == account, ct);
    }

    public async Task<ReportingRoster?> ReadRosterAsync(Guid account, Guid? shop, Guid? afterShop, int take, CancellationToken ct)
    {
        var shops = await (
            from persistedRow35 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
            .AsNoTracking()
            where (((persistedRow35.AccountId != null
                && persistedRow35.AccountId == account)
                && (((shop == null)
                || (persistedRow35.ShopId != null
                && persistedRow35.ShopId == shop))))
                && (((afterShop == null)
                || (persistedRow35.ShopId > afterShop))))
            orderby persistedRow35.ShopId
            select new RosterShop(
                (Guid)persistedRow35.ShopId!,
                persistedRow35.ShopName!,
                (Guid)persistedRow35.RequestId!))
            .Take(take)
            .ToListAsync(ct);
        if (shop is not null
                && afterShop is null
                && shops.Count == 0)
        {
            return null;
        }
        // Raw SQL reason: Pending EF conversion: preserve the ordered PostgreSQL evidence digest within the existing statement snapshot.
        var fingerprint = await db.Database.SqlQuery<string>(
                $"""
                            SELECT md5(coalesce(string_agg(shop_id::text || ':' || request_id::text, ',' ORDER BY shop_id), '')) AS "Value"
                            FROM public.current_shop_affiliations
                            WHERE account_id = {account} AND ({shop}::uuid IS NULL OR shop_id = {shop}::uuid)
                            """)
            .SingleAsync(ct);
        return new(shops, fingerprint);
    }

    public async Task<IReadOnlyList<RestrictionRow>> ReadRestrictionsAsync(
        Guid account,
        Guid[] shops,
        CancellationToken ct) =>
        await (
        from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionRecord>()
        .AsNoTracking()
        where (((r.AccountId == account)
            && (((r.ShopId == null)
            || (r.ShopId != null
            && (shops).Contains((System.Guid)r.ShopId!)))))
            && !((
            from l in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionReleaseRecord>()
        .AsNoTracking()
            where (l.RestrictionId == r.Id)
            select 1)).Any())
        orderby r.EffectiveAt, r.Id
        select new RestrictionRow(r.Id, (Guid?)r.ShopId, r.Mode, (long)r.Version, r.RecordedAt, r.EffectiveAt))
        .ToListAsync(ct);

    public Task<Guid?[]> ReadBlockedScopesAsync(Guid account, Guid[] shops, DateTimeOffset at, CancellationToken ct) =>
        (
        from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
        .AsNoTracking()
        where (((r.AccountId != null
            && r.AccountId == account)
            && (((r.ShopId == null)
            || (r.ShopId != null
            && (shops).Contains((System.Guid)r.ShopId!)))))
            && (r.EffectiveAt <= at))
        select (Guid?)r.ShopId).Distinct()
        .ToArrayAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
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
        await (
        from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalClosureTargetsView>()
        .AsNoTracking()
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureRecord>()
        .AsNoTracking()
        .Where(
            c => ((t.ClosureId != null
            && c.Id == t.ClosureId)
            && (t.AccountId != null
            && c.AccountId == t.AccountId)))
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        .Where(
            a => (((a.AccountId != null
            && t.AccountId != null
            && a.AccountId == t.AccountId)
            && (a.ShopId != null
            && t.ShopId != null
            && a.ShopId == t.ShopId))
            && (a.RequestId != null
            && t.AffiliationRequestId != null
            && a.RequestId == t.AffiliationRequestId)))
        where ((t.AccountId != null
            && t.AccountId == account)
            && (t.ShopId != null
            && (shops).Contains((System.Guid)t.ShopId!)))
        orderby c.RecordedAt descending, t.ClosureId
        select new ClosureRow((Guid)t.ShopId!, (Guid)t.ClosureId!, c.RecordedAt, (c.ShopId == null)))
        .ToListAsync(ct);

    public async Task<DateTimeOffset?> ReadAccountClosedAtAsync(
        Guid account,
        CancellationToken ct) =>
        await db.SelectScalar(
            () => (
        from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalClosureTargetsView>()
        .AsNoTracking()
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureRecord>()
        .AsNoTracking()
        .Where(
            c => ((t.ClosureId != null
            && c.Id == t.ClosureId)
            && (t.AccountId != null
            && c.AccountId == t.AccountId)))
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        .Where(
            a => (((a.AccountId != null
            && t.AccountId != null
            && a.AccountId == t.AccountId)
            && (a.ShopId != null
            && t.ShopId != null
            && a.ShopId == t.ShopId))
            && (a.RequestId != null
            && t.AffiliationRequestId != null
            && a.RequestId == t.AffiliationRequestId)))
        where ((t.AccountId != null
            && t.AccountId == account)
            && (c.ShopId == null))
        select (DateTimeOffset?)c.RecordedAt).Max())
        .SingleAsync(ct);

    /// <summary>Counts and maxima cover every bound observation for the selected shops, not one page of devices.</summary>
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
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
