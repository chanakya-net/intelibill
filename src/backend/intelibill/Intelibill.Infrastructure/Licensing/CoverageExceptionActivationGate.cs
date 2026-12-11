using Intelibill.Shared.Web.Persistence;
using Intelibill.Infrastructure.Data.Records;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Licensing;

internal static class CoverageExceptionActivationGate
{

    internal static Task<bool> ActivatedAsync(
        ApplicationDbContext db,
        Guid exceptionId,
        string leg,
        Guid accountId,
        Guid shopId,
        CancellationToken ct) =>
        db.Set<MerchantCoverageExceptionActivationRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (((persistedRow.ExceptionId == exceptionId
            && persistedRow.Leg == leg)
            && persistedRow.AccountId == accountId)
            && persistedRow.ShopId == shopId))
        .AnyAsync(ct);

    private static Task<bool> IsValidOutgoingAsync(
        ApplicationDbContext db,
        EntitlementSnapshotV1 snapshot,
        Guid exceptionId,
        long generation,
        CancellationToken ct)
    {
        return db.SelectScalar(
                () => ((
            from c in db.Set<Intelibill.Infrastructure.Data.Records.MerchantCoverageExceptionCutoffRecord>()
            .AsNoTracking()
            where ((((((c.ExceptionId == exceptionId)
                && (c.Generation == generation))
                && (c.AccountId == snapshot.AccountId))
                && (c.ShopId == snapshot.ShopId))
                && (c.AffiliationRequestId == snapshot.AffiliationRequestId))
                && (((snapshot.Shop!.AccessEndsAt == null)
                || (snapshot.Shop.AccessEndsAt <= c.CutoffAt))))
            select 1)).Any())
            .SingleAsync(ct);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static async Task<string> CheckAsync(
        ApplicationDbContext db,
        EntitlementSnapshotV1 snapshot,
        Guid exceptionId,
        string leg,
        long generation,
        DateTimeOffset now,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        if (leg == CoverageReplacementExceptionsV1.OutgoingLeg)
        {
            var validOutgoing = await IsValidOutgoingAsync(db, snapshot, exceptionId, generation, ct);
            if (!validOutgoing)
            {
                return "Invalid";
            }

            return await ActivatedAsync(db, exceptionId, leg, snapshot.AccountId, snapshot.ShopId, ct) ? "Activated" : "Ready";
        }

        if (await ActivatedAsync(db, exceptionId, leg, snapshot.AccountId, snapshot.ShopId, ct))
        {
            return "Activated";
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var consentAndDecision = await db.Database.SqlQuery<DecisionCheck?>(
                $"""
                            SELECT d.overlap_disposition, d.requested_early_start_at, d.paid_cutover_at
                            FROM public.merchant_coverage_exception_decisions d
                            WHERE d.exception_id = {exceptionId} AND d.generation = {generation} AND d.outcome = 'Consumed'
                                AND d.account_id = {snapshot.AccountId} AND d.incoming_shop_id = {snapshot.ShopId}
                                AND d.incoming_affiliation_id = {snapshot.AffiliationRequestId}
                                AND EXISTS (SELECT FROM public.coverage_exception_consent_events e
                                    JOIN public.shop_memberships m ON m.shop_id = e.shop_id AND m.id = e.membership_id
                                        AND m.user_id = e.actor_id
                                    WHERE e.exception_id = {exceptionId} AND e.leg = 'Incoming' AND e.kind = 'Accepted'
                                        AND e.shop_id = {snapshot.ShopId} AND e.account_id = {snapshot.AccountId}
                                        AND e.affiliation_request_id = {snapshot.AffiliationRequestId}
                                        AND e.member_allowance = {snapshot.Shop!.MemberAllowance}
                                        AND m.authority_version = e.authority_version AND m.role = 'Owner' AND m.status = 'Active'
                                        AND NOT EXISTS (SELECT FROM public.coverage_exception_consent_events v
                                            WHERE v.exception_id = e.exception_id AND v.leg = 'Incoming' AND v.kind = 'Revoked')
                                        AND (SELECT count(*) FROM public.shop_memberships WHERE shop_id = e.shop_id
                                            AND status = 'Active') <= e.member_allowance)
                            """)
            .SingleOrDefaultAsync(ct);
        if (consentAndDecision is null)
        {
            return "Invalid";
        }

        if (leg == CoverageReplacementExceptionsV1.IncomingCourtesyLeg)
        {
            if (consentAndDecision.OverlapDisposition != CoverageReplacementExceptionsV1.CourtesyBridgeDisposition
                    || snapshot.Shop!.Basis != "Complimentary"
                    || snapshot.Shop.StartsAt is not { } courtesyStartsAt
                    || courtesyStartsAt < consentAndDecision.RequestedEarlyStartAt
                    || courtesyStartsAt >= consentAndDecision.PaidCutoverAt
                    || snapshot.Shop.AccessEndsAt != consentAndDecision.PaidCutoverAt)
            {
                return "Invalid";
            }

            return now < courtesyStartsAt ? "Waiting" : "Ready";
        }

        if (leg != CoverageReplacementExceptionsV1.IncomingPaidLeg
                || snapshot.Shop!.Basis != "Paid")
        {
            return "Invalid";
        }

        var released = await db.ExceptionOutgoingReleased(exceptionId, generation, now)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct);
        return released ? "Ready" : "Waiting";
    }

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static Task<int> RecordAsync(ApplicationDbContext db, EntitlementSnapshotV1 snapshot,
        Guid exceptionId, string leg, long generation, DateTimeOffset now, CancellationToken ct) =>
#pragma warning restore IB1004
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.merchant_coverage_exception_activations (
                exception_id, leg, generation, shop_id, account_id, event_id, shop_revision, activated_at)
            VALUES ({exceptionId}, {leg}, {generation}, {snapshot.ShopId}, {snapshot.AccountId},
                {snapshot.EventId}, {snapshot.Shop!.Revision}, {now})
            ON CONFLICT (exception_id, leg) DO NOTHING
            """, ct);

    private sealed record DecisionCheck(string OverlapDisposition, DateTimeOffset RequestedEarlyStartAt,
        DateTimeOffset PaidCutoverAt);
}
