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
        var previous = await db.SqlQuery<Registration>($"""
            SELECT shop_reference, revision FROM public.shop_registrations WHERE shop_id = {shop.Id}
            """).SingleOrDefaultAsync(ct);
        var reference = previous?.ShopReference ?? await ReserveAsync(shop.Id, ct);
        var revision = (previous?.Revision ?? 0) + 1;
        if (previous is not null)
            await db.ExecuteSqlAsync($"UPDATE public.shop_registrations SET revision = {revision} WHERE shop_id = {shop.Id}", ct);

        var snapshot = new ShopRegistrationV1(1, Guid.NewGuid(), shop.Id, revision, shop.Name, shop.City, reference);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var digest = SignedServiceAssertion.Digest(bytes);
        await db.ExecuteSqlAsync($"""
            INSERT INTO public.shop_registration_outbox (event_id, shop_id, revision, payload, digest)
            VALUES ({snapshot.EventId}, {shop.Id}, {revision}, {bytes}, {digest})
            """, ct);
    }

    private async Task<string> ReserveAsync(Guid shopId, CancellationToken ct)
    {
        while (true)
        {
            var reference = BusinessReferences.Create("SHP");
            var inserted = await _context.Database.ExecuteSqlAsync($"""
                INSERT INTO public.shop_registrations (shop_id, shop_reference, revision) VALUES ({shopId}, {reference}, 1)
                ON CONFLICT (shop_reference) DO NOTHING
                """, ct);
            if (inserted == 1) return reference;
        }
    }

    public async Task<IReadOnlyList<ShopRegistrationStatus>> ReadRegistrationsAsync(Guid userId, CancellationToken ct) =>
        await _context.Database.SqlQuery<ShopRegistrationStatus>($"""
            SELECT r.shop_id, r.shop_reference, CASE WHEN m.role = 'Owner' THEN
                CASE WHEN r.ack_revision = r.revision THEN 'Acknowledged' ELSE 'Pending' END END AS registration_status
            FROM public.shop_registrations r JOIN public.shop_memberships m ON m.shop_id = r.shop_id
            WHERE m.user_id = {userId} AND m.status = 'Active'
            """).ToListAsync(ct);

    private sealed record Registration(string ShopReference, long Revision);
}
