using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class SuspensionStore(LicensingDbContext db, EntitlementPublisher publisher) : ISuspensionStore
{
    public async Task<CustomerSuspensionV1?> ReadCustomerAsync(Guid account, Guid shop, DateTimeOffset at, CancellationToken ct) =>
        await ReadCurrentAsync(account, shop, null, at, ct) is { EffectiveAt: { } effectiveAt } restriction
            ? new(restriction.Mode, effectiveAt, restriction.CustomerExplanation) : null;

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<SurvivingRestriction?> ReadCurrentAsync(
        Guid account,
        Guid shop,
        Guid? excluded,
        DateTimeOffset at,
        CancellationToken ct) =>
        db.Database.SqlQuery<SurvivingRestriction>($"""
            SELECT id, mode, effective_at, customer_explanation FROM public.active_operational_restrictions
            WHERE account_id = {account} AND (shop_id IS NULL OR shop_id = {shop}) AND id IS DISTINCT FROM {excluded}::uuid
            ORDER BY CASE WHEN effective_at > {at} THEN 2 WHEN mode = 'Security' THEN 0 ELSE 1 END,
                effective_at, id LIMIT 1
            """).SingleOrDefaultAsync(ct);

    public Task LockAccountAsync(Guid account, CancellationToken ct) => BillingAccountLock.TakeAsync(db, account, ct);

    public async Task<string?> ReadAccountNameAsync(Guid account, CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.RestrictionAccountId, account.ToString("D"), ct);
        return await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccount>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.Id == account)
            .Select(persistedRow => persistedRow.Name)
            .SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<SuspensionShop>> ReadShopsAsync(Guid account, Guid? shop, CancellationToken ct) =>
        await (
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.SubscriptionCoverageTermRecord>()
        .AsNoTracking()
        .Where(
            t => (a.AccountId != null
            && a.AccountId == t.AccountId)
            && (a.TermId != null
            && a.TermId == t.TermId)).DefaultIfEmpty()
        where ((a.AccountId != null
            && a.AccountId == account)
            && (((shop == null)
            || (a.ShopId != null
            && a.ShopId == shop))))
        orderby a.ShopId
        select new SuspensionShop((Guid)a.ShopId!, a.ShopName!, (Guid)a.RequestId!, t.Mode))
        .ToListAsync(ct);

    public async Task<(long Version, bool Active)> ReadVersionAsync(Guid account, Guid? shop, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var head = await db.Database.SqlQuery<ScopeVersion>($"""
            SELECT COALESCE(l.version, r.version) AS version, l.id IS NULL AS active
            FROM public.operational_restrictions r LEFT JOIN public.operational_restriction_releases l ON l.restriction_id = r.id
            WHERE r.account_id = {account} AND r.shop_id IS NOT DISTINCT FROM {shop}::uuid
            ORDER BY r.version DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);
        return head is null ? (0, false) : (head.Version, head.Active);
    }

    public Task<SavedSuspension?> ReadOperationAsync(Guid account, Guid key, CancellationToken ct) =>
        (
        from persistedRow109 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionRecord>()
        .AsNoTracking()
        where ((persistedRow109.AccountId == account)
            && (persistedRow109.OperationKey == key))
        select new SavedSuspension(
            persistedRow109.Id,
            persistedRow109.AccountId,
            (Guid?)persistedRow109.ShopId,
            (long)persistedRow109.Version,
            persistedRow109.Mode,
            persistedRow109.EffectiveAt,
            persistedRow109.CustomerExplanation,
            persistedRow109.InternalReason,
            persistedRow109.ReviewReference,
            persistedRow109.ActorId,
            persistedRow109.SessionId,
            persistedRow109.RecordedAt,
            persistedRow109.OperationKey,
            persistedRow109.PayloadDigest))
        .SingleOrDefaultAsync(ct);

    public Task<SavedSuspension?> ReadAsync(Guid account, Guid id, CancellationToken ct) =>
        (
        from persistedRow110 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionRecord>()
        .AsNoTracking()
        where ((persistedRow110.AccountId == account)
            && (persistedRow110.Id == id))
        select new SavedSuspension(
            persistedRow110.Id,
            persistedRow110.AccountId,
            (Guid?)persistedRow110.ShopId,
            (long)persistedRow110.Version,
            persistedRow110.Mode,
            persistedRow110.EffectiveAt,
            persistedRow110.CustomerExplanation,
            persistedRow110.InternalReason,
            persistedRow110.ReviewReference,
            persistedRow110.ActorId,
            persistedRow110.SessionId,
            persistedRow110.RecordedAt,
            persistedRow110.OperationKey,
            persistedRow110.PayloadDigest))
        .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<SavedSuspension>> ListAsync(Guid account, CancellationToken ct) =>
        await (
        from persistedRow111 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionRecord>()
        .AsNoTracking()
        where (persistedRow111.AccountId == account)
        orderby persistedRow111.RecordedAt descending, persistedRow111.Id
        select new SavedSuspension(
            persistedRow111.Id,
            persistedRow111.AccountId,
            (Guid?)persistedRow111.ShopId,
            (long)persistedRow111.Version,
            persistedRow111.Mode,
            persistedRow111.EffectiveAt,
            persistedRow111.CustomerExplanation,
            persistedRow111.InternalReason,
            persistedRow111.ReviewReference,
            persistedRow111.ActorId,
            persistedRow111.SessionId,
            persistedRow111.RecordedAt,
            persistedRow111.OperationKey,
            persistedRow111.PayloadDigest))
        .ToListAsync(ct);

    public async Task SaveAsync(
        SavedSuspension saved,
        IReadOnlyList<SuspensionShop> shops,
        CancellationToken ct)
    {
        {
            var statementRow = CreateOperationalRestrictionRecordForSave(saved);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        if (saved.ShopId is null)
        {
            await AdvanceAccountAsync(saved, ct);
        }

        foreach (var shop in shops)
        {
            var snapshot = await publisher.PublishSuspensionAsync(saved.AccountId, shop.ShopId, saved.RecordedAt, ct);
            {
                var statementRow = CreateOperationalRestrictionDeliveryRecordForSave(saved, shop, snapshot);
                await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
                {
                    statementWrite.Add(statementRow);
                    await statementWrite.SaveChangesAsync(ct);
                }
            }
        }
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    public async Task<IReadOnlyList<SuspensionDelivery>> ReadDeliveryAsync(Guid id, CancellationToken ct) =>
        await db.Database.SqlQuery<SuspensionDelivery>($"""
            SELECT a.shop_id, a.shop_name, delivery.account_revision, delivery.shop_revision,
                CASE delivery.status WHEN 'Applied' THEN 'Acknowledged'
                    WHEN 'NeedsReview' THEN 'NeedsReview' WHEN 'DeadLetter' THEN 'NeedsReview'
                    ELSE 'Pending' END AS status
            FROM public.operational_restrictions r
            JOIN public.current_shop_affiliations a ON a.account_id = r.account_id
                AND (r.shop_id IS NULL OR r.shop_id = a.shop_id)
            LEFT JOIN public.operational_restriction_releases released ON released.restriction_id = r.id
            LEFT JOIN public.operational_restriction_deliveries d ON d.restriction_id = r.id AND d.shop_id = a.shop_id
            LEFT JOIN public.entitlement_snapshots original ON original.event_id = d.event_id
            LEFT JOIN LATERAL (
                SELECT max(l.prior_revision) AS revision
                FROM public.operational_restriction_releases l JOIN public.operational_restrictions prior ON prior.id = l.restriction_id
                WHERE prior.account_id = r.account_id AND prior.shop_id IS NOT DISTINCT FROM r.shop_id AND prior.version < r.version
            ) previous ON true
            LEFT JOIN LATERAL (
                SELECT s.account_revision, s.shop_revision, o.status
                FROM public.entitlement_snapshots s
                JOIN public.entitlement_outbox o USING (event_id)
                JOIN public.entitlement_messages m USING (event_id)
                CROSS JOIN LATERAL (
                    SELECT convert_from(m.payload, 'UTF8')::jsonb
                        -> (CASE WHEN r.shop_id IS NULL THEN 'account' ELSE 'shop' END)
                        -> 'suspension' AS facts,
                        CASE WHEN r.shop_id IS NULL THEN s.account_revision ELSE s.shop_revision END AS revision
                ) proof
                WHERE s.account_id = a.account_id AND s.shop_id = a.shop_id
                    AND s.affiliation_request_id = a.request_id
                    AND (original.affiliation_request_id IS DISTINCT FROM a.request_id OR
                        (s.account_revision >= original.account_revision AND s.shop_revision >= original.shop_revision))
                    AND (previous.revision IS NULL OR proof.revision > previous.revision + 1)
                    AND (released.prior_revision IS NULL OR proof.revision <= released.prior_revision)
                    AND proof.facts->>'mode' = r.mode
                    AND (proof.facts->>'effectiveAt')::timestamptz = r.effective_at
                    AND proof.facts->>'customerExplanation' = r.customer_explanation
                ORDER BY (o.status = 'Applied') DESC, s.shop_revision DESC
                LIMIT 1
            ) delivery ON true
            WHERE r.id = {id}
                AND (released.restriction_id IS NULL OR d.event_id IS NOT NULL OR EXISTS (
                    SELECT FROM public.entitlement_snapshots s
                    WHERE s.account_id = a.account_id AND s.shop_id = a.shop_id
                        AND s.affiliation_request_id = a.request_id
                        AND (CASE WHEN r.shop_id IS NULL THEN s.account_revision ELSE s.shop_revision END)
                            <= released.prior_revision
                ))
            ORDER BY a.shop_id
            """).ToListAsync(ct);

    private sealed record ScopeVersion(long Version, bool Active);

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    private Task<int> AdvanceAccountAsync(SavedSuspension saved, CancellationToken ct) => db.Database.ExecuteSqlAsync($"""
        INSERT INTO public.entitlement_account_heads (account_id, revision, upstream_verified_at, restriction)
        VALUES ({saved.AccountId}, 1, {saved.RecordedAt}, {saved.Mode})
        ON CONFLICT (account_id) DO UPDATE SET revision = entitlement_account_heads.revision + 1,
            restriction = EXCLUDED.restriction,
            previous_release_revision = coalesce(entitlement_account_heads.released_revision,
                entitlement_account_heads.previous_release_revision),
            released_revision = NULL
        """, ct);
}
