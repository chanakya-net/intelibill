using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{

    public async Task<ClosedBillingAccountV1?> ReadAccountClosureAsync(Guid account, CancellationToken ct)
    {
        var row = await db.Set<OperationalClosureRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.AccountId == account
                && persistedRow.ShopId == null))
            .Select(
                persistedRow => new SavedClosure(
                persistedRow.Id,
                persistedRow.AccountId,
                persistedRow.ActorId,
                (Guid?)persistedRow.ShopId,
                persistedRow.OperationKey,
                persistedRow.RequestDigest,
                persistedRow.RecordedAt))
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var saved = await ReadSavedAsync(row, ct);
        return new(
                account,
                saved.SavedAt,
                saved.FinancialTreatment,
                [..saved.Shops
            .Select(shop => new ClosedBillingAccountShopV1(shop.ShopId, shop.ShopName))]);
    }

    public Task<DateTimeOffset?> ClosedAtAsync(Guid account, Guid shop, CancellationToken ct) =>
        db.SelectScalar(
            () => (
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureRecord>()
        .AsNoTracking()
        from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalClosureTargetsView>()
        .AsNoTracking()
        .Where(
            t => ((t.ClosureId != null
            && t.ClosureId == c.Id)
            && (t.AccountId != null
            && t.AccountId == c.AccountId)))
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
        where ((c.AccountId == account)
            && (t.ShopId != null
            && t.ShopId == shop))
        select (DateTimeOffset?)c.RecordedAt).Min())
        .SingleAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<CheckoutClosureStatus[]> ReadCheckoutClosuresAsync(Guid account, Guid[] shops, CancellationToken ct) =>
        db.Database.SqlQuery<CheckoutClosureStatus>($"""
            SELECT a.shop_id, EXISTS (SELECT FROM public.active_operational_closure_targets t
                WHERE t.account_id = a.account_id AND t.shop_id = a.shop_id AND t.affiliation_request_id = a.request_id) AS closed,
                opening.revision AS reopening_revision,
                EXISTS (SELECT FROM public.applied_entitlement_shop_receipts receipt
                    WHERE receipt.account_id = a.account_id AND receipt.shop_id = a.shop_id
                        AND receipt.affiliation_request_id = a.request_id
                        AND receipt.closure_revision = opening.revision) AS reopening_acknowledged
            FROM public.current_shop_affiliations a
            LEFT JOIN LATERAL (
                SELECT max(s.shop_revision) AS revision FROM public.operational_closure_reopenings r
                JOIN public.entitlement_snapshots s ON s.event_id = r.event_id
                WHERE r.account_id = a.account_id AND r.shop_id = a.shop_id
                    AND r.affiliation_request_id = a.request_id AND r.opens_shop
            ) opening ON true
            WHERE a.account_id = {account} AND a.shop_id = ANY({shops})
            """).ToArrayAsync(ct);
}
