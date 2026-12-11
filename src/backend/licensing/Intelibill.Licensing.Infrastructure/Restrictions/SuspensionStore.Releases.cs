using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Restrictions;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class SuspensionStore
{

    public async Task<SurvivingRestriction?> ReadSurvivingAsync(
        Guid account,
        Guid shop,
        Guid excluded,
        DateTimeOffset at,
        CancellationToken ct)
    {
        var remaining = await ReadCurrentAsync(account, shop, excluded, at, ct);
        if (remaining is not null)
        {
            return remaining;
        }
        // Older account restrictions have no reasoned application to preview or release.
        return await (
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementAccountHeadRecord>()
            .AsNoTracking()
            where (((h.AccountId == account)
                && (h.Restriction == "Trading"
                || h.Restriction == "Security"))
                && !((
                from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
            .AsNoTracking()
                where ((r.AccountId != null
                && r.AccountId == account)
                && (r.ShopId == null))
                select 1)).Any())
            select new SurvivingRestriction(
                (Guid?)null,
                h.Restriction,
                (DateTimeOffset?)null,
                "Contact support about shop access."))
            .SingleOrDefaultAsync(ct);
    }

    public Task<SavedRelease?> ReadReleaseAsync(Guid account, Guid restriction, CancellationToken ct) =>
        (
        from persistedRow126 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionReleaseRecord>()
        .AsNoTracking()
        where ((persistedRow126.AccountId == account)
            && (persistedRow126.RestrictionId == restriction))
        select new SavedRelease(
            persistedRow126.Id,
            persistedRow126.RestrictionId,
            persistedRow126.AccountId,
            (long)persistedRow126.Version,
            persistedRow126.ReleasedAt,
            persistedRow126.ReleasedBy,
            persistedRow126.SessionId,
            persistedRow126.MfaVerifiedAt,
            persistedRow126.Reason,
            persistedRow126.OperationKey,
            persistedRow126.PayloadDigest))
        .SingleOrDefaultAsync(ct);

    public Task<SavedRelease?> ReadReleaseOperationAsync(Guid account, Guid key, CancellationToken ct) =>
        (
        from persistedRow127 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionReleaseRecord>()
        .AsNoTracking()
        where ((persistedRow127.AccountId == account)
            && (persistedRow127.OperationKey == key))
        select new SavedRelease(
            persistedRow127.Id,
            persistedRow127.RestrictionId,
            persistedRow127.AccountId,
            (long)persistedRow127.Version,
            persistedRow127.ReleasedAt,
            persistedRow127.ReleasedBy,
            persistedRow127.SessionId,
            persistedRow127.MfaVerifiedAt,
            persistedRow127.Reason,
            persistedRow127.OperationKey,
            persistedRow127.PayloadDigest))
        .SingleOrDefaultAsync(ct);

    public async Task ReleaseAsync(
        SavedSuspension saved,
        SavedRelease release,
        IReadOnlyList<ReleaseShopImpact> shops,
        CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.operational_restriction_releases
                                (id, restriction_id, account_id, version, prior_revision, released_at, released_by, session_id,
                                 mfa_verified_at, reason, operation_key, payload_digest)
                            VALUES ({release.Id}, {saved.Id}, {saved.AccountId}, {release.Version},
                                CASE WHEN {saved.ShopId}::uuid IS NULL THEN
                                    (SELECT revision FROM public.entitlement_account_heads WHERE account_id = {saved.AccountId})
                                ELSE (SELECT revision FROM public.entitlement_shop_heads
                                    WHERE account_id = {saved.AccountId} AND shop_id = {saved.ShopId}) END,
                                {release.ReleasedAt}, {release.ReleasedBy}, {release.SessionId}, {release.MfaVerifiedAt},
                                {release.Reason}, {release.OperationKey}, {release.PayloadDigest})
                            """,
                ct);
        if (saved.ShopId is null)
        {
            await db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementAccountHeadRecord>()
                .Where(row => row.AccountId == saved.AccountId)
                .ExecuteUpdateAsync(
                    setters => setters
                .SetProperty(row => row.Revision, row => row.Revision + 1)
                .SetProperty(row => row.ReleasedRevision, row => row.Revision)
                .SetProperty(row => row.PreviousReleaseRevision, (System.Int64?)null)
                .SetProperty(row => row.Restriction, "Unrestricted")
                .SetProperty(
                    row => row.UpstreamVerifiedAt,
                    row => (row.UpstreamVerifiedAt > release.ReleasedAt ? row.UpstreamVerifiedAt : release.ReleasedAt)),
                    ct);
        }

        foreach (var shop in shops)
        {
            var snapshot = await publisher.PublishSuspensionAsync(saved.AccountId, shop.ShopId, release.ReleasedAt, ct);
            {
                var statementRow = CreateOperationalRestrictionReleaseDeliveryRecordForRelease(release, saved, shop, snapshot);
                await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
                {
                    statementWrite.Add(statementRow);
                    await statementWrite.SaveChangesAsync(ct);
                }
            }
        }
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    public async Task<IReadOnlyList<SuspensionDelivery>> ReadReleaseDeliveryAsync(Guid release, CancellationToken ct) =>
        await db.Database.SqlQuery<SuspensionDelivery>($"""
            SELECT a.shop_id, a.shop_name, delivery.account_revision, delivery.shop_revision,
                CASE delivery.status WHEN 'Applied' THEN 'Acknowledged'
                    WHEN 'NeedsReview' THEN 'NeedsReview' WHEN 'DeadLetter' THEN 'NeedsReview'
                    ELSE 'Pending' END AS status
            FROM public.operational_restriction_releases l
            JOIN public.operational_restrictions r ON r.id = l.restriction_id
            JOIN public.current_shop_affiliations a ON a.account_id = l.account_id AND (r.shop_id IS NULL OR r.shop_id = a.shop_id)
            LEFT JOIN public.operational_restriction_release_deliveries d ON d.release_id = l.id AND d.shop_id = a.shop_id
            LEFT JOIN public.entitlement_snapshots original ON original.event_id = d.event_id
            LEFT JOIN LATERAL (
                SELECT s.account_revision, s.shop_revision, o.status
                FROM public.entitlement_snapshots s
                JOIN public.entitlement_outbox o USING (event_id)
                JOIN public.entitlement_messages m USING (event_id)
                CROSS JOIN LATERAL (SELECT convert_from(m.payload, 'UTF8')::jsonb AS payload) wire
                WHERE s.account_id = a.account_id AND s.shop_id = a.shop_id AND s.affiliation_request_id = a.request_id
                    AND (original.affiliation_request_id IS DISTINCT FROM a.request_id OR
                        (s.account_revision >= original.account_revision AND s.shop_revision >= original.shop_revision))
                    AND CASE WHEN r.shop_id IS NULL THEN coalesce((wire.payload->'account'->>'releasedRevision')::bigint,
                        (wire.payload->'account'->>'previousReleaseRevision')::bigint)
                        ELSE (wire.payload->'shop'->>'releasedRevision')::bigint END >= l.prior_revision
                ORDER BY (o.status = 'Applied') DESC, s.shop_revision DESC
                LIMIT 1
            ) delivery ON true
            WHERE l.id = {release}
            ORDER BY a.shop_id
            """).ToListAsync(ct);
}
