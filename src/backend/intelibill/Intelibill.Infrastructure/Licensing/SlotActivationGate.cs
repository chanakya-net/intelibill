using Intelibill.Shared.Web.Persistence;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Licensing;

/// <summary>
/// An assigned slot may trade only after this shop's own live member check succeeded under the licence fence.
/// The assignment is named by the signed head itself, so a head without one never reads the slot tables.
/// </summary>
internal static class SlotActivationGate
{

    internal static Task<Guid?> FindPendingAsync(
        ApplicationDbContext db,
        Guid shop,
        Guid account,
        Guid affiliationRequest,
        Guid assignment,
        CancellationToken ct) =>
        (
        from e in db.Set<Intelibill.Infrastructure.Data.Records.CoverageSlotConsentEventRecord>()
        .AsNoTracking()
        where ((((((e.ShopId == shop)
            && (e.AccountId == account))
            && (e.AffiliationRequestId == affiliationRequest))
            && (e.AssignmentId == assignment))
            && (e.Kind == "Accepted"))
            && !((
            from a in db.Set<Intelibill.Infrastructure.Data.Records.CoverageSlotActivationRecord>()
        .AsNoTracking()
            where (a.AssignmentId == e.AssignmentId)
            select 1)).Any())
        select (Guid?)e.AssignmentId)
        .Take(1)
        .SingleOrDefaultAsync(ct);

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static Task<int> RecordAsync(ApplicationDbContext db, Guid assignment, Guid shop, Guid account, Guid eventId,
        DateTimeOffset at, CancellationToken ct) =>
#pragma warning restore IB1004
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.coverage_slot_activations (assignment_id, shop_id, account_id, event_id, activated_at)
            VALUES ({assignment}, {shop}, {account}, {eventId}, {at})
            ON CONFLICT (assignment_id) DO NOTHING
            """, ct);
}
