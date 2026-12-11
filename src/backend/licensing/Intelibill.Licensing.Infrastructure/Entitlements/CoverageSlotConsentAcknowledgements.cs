using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Restrictions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed class CoverageSlotConsentAcknowledgements(LicensingDbContext db, CoverageSlotAssignmentStore slots,
    EntitlementPublisher publisher, [FromKeyedServices(CheckoutOrdersV1.Policy)] TimeProvider clock)
{

    internal async Task<bool> ApplyAsync(CoverageSlotConsentV1 consent, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
        await db.Database.ExecuteSqlAsync(
                $"""
                                    SELECT set_config('app.slot_assignment_id',{consent.AssignmentId.ToString("D")},true),
                                        pg_advisory_xact_lock(hashtextextended('g'||{consent.ShopId}::text,0))
                                    """,
                ct);
        var row = await db.Set<CoverageSlotAssignmentRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((((((persistedRow.AssignmentId == consent.AssignmentId
                && persistedRow.AccountId == consent.AccountId)
                && persistedRow.ShopId == consent.ShopId)
                && persistedRow.AffiliationRequestId == consent.AffiliationRequestId)
                && persistedRow.TermId == consent.TermId)
                && persistedRow.CoverageEndsAt == consent.CoverageEndsAt)
                && persistedRow.MemberAllowance == consent.MemberAllowance))
            .Select(
                persistedRow => new RequestRow(
                persistedRow.RequesterId,
                (int)persistedRow.RequesterRevision,
                persistedRow.CreatedAt,
                persistedRow.ExpiresAt,
                (int)persistedRow.Capacity,
                (long)persistedRow.CancellationRevision,
                persistedRow.State))
            .SingleOrDefaultAsync(ct);
        if (row is null
                || consent.AcceptedAt < row.CreatedAt
                || consent.AcceptedAt >= row.ExpiresAt
                || consent.AcceptedAt > now)
        {
            return false;
        }

        if (row.State == "Expired")
        {
            return true;
        }

        if (row.State != "AwaitingConsent")
        {
            return false;
        }

        var reason = await RefusalAsync(consent, row, now, ct);
        var updated = await db.Set<CoverageSlotAssignmentRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == consent.AccountId
                && persistedRow.AssignmentId == consent.AssignmentId)
                && persistedRow.State == "AwaitingConsent"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, (reason is null ? "Applied" : "Refused"))
            .SetProperty(persistedRow => persistedRow.ConsentEvent, consent.EventId)
            .SetProperty(persistedRow => persistedRow.Reason, reason)
            .SetProperty(
                persistedRow => persistedRow.AppliedAt,
                (reason is null ? (DateTimeOffset?)now : null)),
                ct);
        if (updated != 1)
        {
            return false;
        }

        if (reason is null)
        {
            await PublishAsync(consent, now, ct);
        }

        return true;
    }

    private async Task<string?> RefusalAsync(
        CoverageSlotConsentV1 c,
        RequestRow row,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var source = await slots.SourceAsync(c.AccountId, c.TermId, now, ct);
        if (now >= c.CoverageEndsAt
                || source is not null
                && now >= source.EndsAt)
        {
            return "TermEnded";
        }

        if (now >= row.ExpiresAt)
        {
            return "RequestExpired";
        }

        if (c.ActiveMembers > c.MemberAllowance)
        {
            return "MemberCapacityExceeded";
        }

        if (await ClosureStore.AccountClosedAsync(db, c.AccountId, ct))
        {
            return "AccountClosed";
        }

        await db.SetLocalConfigAsync(LicensingSessionSetting.BillingActorId, row.RequesterId.ToString("D"), ct);
        var authorized = await (
            from persistedRow157 in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            where ((((persistedRow157.AccountId == c.AccountId)
                && (persistedRow157.MerchantUserId == row.RequesterId))
                && (persistedRow157.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
                && (persistedRow157.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1)
                || persistedRow157.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(2)))
            select (int)persistedRow157.Revision)
            .ForShare()
            .ToListAsync(ct);
        if (authorized is not [var revision]
                || revision != row.RequesterRevision)
        {
            return "RequesterChanged";
        }

        if (source is null
                || source.Capacity != row.Capacity
                || source.Members != c.MemberAllowance
                || source.EndsAt != c.CoverageEndsAt
                || source.CancellationRevision != row.CancellationRevision
                || source.CancellationRevision % 2 != 0)
        {
            return "SourceChanged";
        }

        if (!source.Available)
        {
            return "SlotUnavailable";
        }

        var eligible = await db.SlotShopEligible(c.AccountId, c.ShopId, now, source.AccessEndsAt)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct);
        return eligible ? null : "ShopCovered";
    }

    private async Task PublishAsync(CoverageSlotConsentV1 c, DateTimeOffset now, CancellationToken ct)
    {
        // The slot link covers the shop from the instant its assignment was applied, under the account and shop locks.
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.payment_fulfilment_shops(account_id,order_id,term_id,shop_id,affiliation_request_id,
                    coverage_from,slot_assignment_id)
                SELECT account_id,order_id,term_id,shop_id,affiliation_request_id,applied_at,assignment_id
                FROM public.coverage_slot_assignments
                WHERE assignment_id={c.AssignmentId} AND account_id={c.AccountId} AND state='Applied'
            """, ct);
        var snapshot = await publisher.PublishShopChangeAsync(c.AccountId, c.ShopId, now, ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.coverage_slot_assignment_deliveries(assignment_id,account_id,shop_id,event_id)
            VALUES({c.AssignmentId},{c.AccountId},{c.ShopId},{snapshot.EventId})
            """, ct);
    }

    private sealed record RequestRow(Guid RequesterId, int RequesterRevision, DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt, int Capacity, long CancellationRevision, string State);
}
