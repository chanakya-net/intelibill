using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed partial class ShopRepository
{

    // The creating transaction or the setup shop lock serializes every revision of this shop.
    public async Task PublishRegistrationAsync(Shop shop, CancellationToken ct)
    {
        var db = _context.Database;
        var previous = await _context.Set<Intelibill.Infrastructure.Data.Records.ShopRegistrationRecord>()
            .AsNoTracking()
            .Where(row => row.ShopId == shop.Id)
            .Select(row => new Registration(row.ShopReference, row.Revision))
            .SingleOrDefaultAsync(ct);
        var reference = previous?.ShopReference ?? await ReserveAsync(shop.Id, ct);
        var revision = (previous?.Revision ?? 0) + 1;
        if (previous is not null)
        {
            await _context.Set<Intelibill.Infrastructure.Data.Records.ShopRegistrationRecord>()
                .Where(row => row.ShopId == shop.Id)
                .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.Revision, revision), ct);
        }

        var snapshot = new ShopRegistrationV1(1, Guid.NewGuid(), shop.Id, revision, shop.Name, shop.City, reference);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var digest = SignedServiceAssertion.Digest(bytes);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.ExecuteSqlAsync(
                $"""
                        INSERT INTO public.shop_registration_outbox (event_id, shop_id, revision, payload, digest)
                        VALUES ({snapshot.EventId}, {shop.Id}, {revision}, {bytes}, {digest})
                        """,
                ct);
    }

    private async Task<string> ReserveAsync(Guid shopId, CancellationToken ct)
    {
        while (true)
        {
            var reference = BusinessReferences.Create("SHP");
            // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
            var inserted = await _context.Database.ExecuteSqlAsync($"""
                INSERT INTO public.shop_registrations (shop_id, shop_reference, revision) VALUES ({shopId}, {reference}, 1)
                ON CONFLICT (shop_reference) DO NOTHING
                """, ct);
            if (inserted == 1)
            {
                return reference;
            }
        }
    }

    public async Task<IReadOnlyList<ShopRegistrationStatus>> ReadRegistrationsAsync(Guid userId, CancellationToken ct) =>
        await (
        from r in _context.Set<Intelibill.Infrastructure.Data.Records.ShopRegistrationRecord>()
        .AsNoTracking()
        from m in _context.Set<Intelibill.Domain.Entities.ShopMembership>()
        .AsNoTracking()
        .Where(m => (m.ShopId == r.ShopId))
        where ((m.UserId == userId)
            && (m.Status == Intelibill.Domain.Enums.MembershipStatus.Active))
        select new ShopRegistrationStatus(
            r.ShopId,
            r.ShopReference,
            ((m.Role == Intelibill.Domain.Enums.ShopRole.Owner) ? ((r.AckRevision == r.Revision) ? "Acknowledged" : "Pending") : null)))
        .ToListAsync(ct);

    private sealed record Registration(string ShopReference, long Revision);
}
