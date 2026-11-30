using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{
    public Task<ReopeningChoiceV1[]> OpenReopeningsAsync(Guid account, Guid shop, Guid affiliation, CancellationToken ct) =>
        db.Database.SqlQuery<ReopeningChoiceV1>($"""
            SELECT c.id AS closure_id, CASE WHEN c.shop_id IS NULL THEN 'Account' ELSE 'Shop' END AS scope,
                c.recorded_at AS closed_at, t.shop_name
            FROM public.active_operational_closure_targets t JOIN public.operational_closures c ON c.id=t.closure_id
            JOIN public.current_shop_affiliations a ON a.account_id=t.account_id AND a.shop_id=t.shop_id AND a.request_id=t.affiliation_request_id
            WHERE t.account_id={account} AND t.shop_id={shop} AND t.affiliation_request_id={affiliation}
            ORDER BY c.recorded_at DESC,c.id LIMIT 100
            """).ToArrayAsync(ct);

    public Task<StoredOwnerConsent?> OwnerConsentAsync(Guid account, Guid closure, Guid shop, Guid actor, ReopeningAuthorityV1 owner,
        CancellationToken ct) =>
        db.Database.SqlQuery<StoredOwnerConsent>($"""
            SELECT actor_id, membership_id, owner_version, business_reference AS reference, display_name, consented_at FROM public.reopening_owner_consents
            WHERE account_id={account} AND closure_id={closure} AND shop_id={shop} AND actor_id={actor}
              AND membership_id={owner.MembershipId} AND owner_version={owner.Version}
            """).SingleOrDefaultAsync(ct);

    public Task<StoredOwnerConsent?> ResolveConsentAsync(Guid account, Guid closure, Guid shop, string reference, CancellationToken ct) =>
        db.Database.SqlQuery<StoredOwnerConsent>($"""
            SELECT actor_id, membership_id, owner_version, business_reference AS reference, display_name, consented_at FROM public.reopening_owner_consents
            WHERE account_id={account} AND closure_id={closure} AND shop_id={shop} AND business_reference={reference}
            """).SingleOrDefaultAsync(ct);

    public Task<ReopeningConsentV1[]> ListOwnerConsentsAsync(Guid account, Guid closure, Guid shop, CancellationToken ct) =>
        db.Database.SqlQuery<ReopeningConsentV1>($"""
            SELECT business_reference AS reference, display_name, consented_at FROM public.reopening_owner_consents
            WHERE account_id={account} AND closure_id={closure} AND shop_id={shop}
            ORDER BY consented_at DESC,business_reference LIMIT 100
            """).ToArrayAsync(ct);

    public async Task<ReopeningConsentV1> SaveOwnerConsentAsync(Guid account, ReopeningTarget target, Guid actor, string name, ReopeningAuthorityV1 owner,
        Guid operation, DateTimeOffset now, CancellationToken ct)
    {
        await ReferenceInsert.RunAsync(db, "reopening_owner_consents", () => db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.reopening_owner_consents
              (account_id,closure_id,shop_id,affiliation_id,actor_id,display_name,operation_key,consented_at,membership_id,owner_version)
            VALUES ({account},{target.ClosureId},{target.ShopId},{target.AffiliationRequestId},{actor},{name},{operation},{now},
                {owner.MembershipId},{owner.Version})
            """, ct), ct);
        var stored = await OwnerConsentAsync(account, target.ClosureId, target.ShopId, actor, owner, ct);
        return stored!.ToContract();
    }
}
