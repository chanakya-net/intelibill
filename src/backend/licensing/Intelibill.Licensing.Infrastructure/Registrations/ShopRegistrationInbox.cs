using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Registrations;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Registrations;

public sealed partial class ShopRegistrationInbox(LicensingDbContext db) : IShopRegistrationInbox
{

    // Call only after the canonical request's signature and payload have been verified.
#pragma warning disable CA1062 // An explicit null guard on shop would change exception behavior.
    public async Task<ShopRegistrationReceiptV1?> ReceiveAsync(ShopRegistrationV1 shop, string digest, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SetLocalConfigAsync(LicensingSessionSetting.RegistrationReceiver, "on", ct);
        await LockAsync(shop, ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var prior = await db.Database.SqlQuery<ShopRegistrationReceiptV1>(
                $"""
                                    SELECT event_id, shop_id, revision, digest FROM public.shop_registration_inbox
                                    WHERE event_id = {shop.EventId} OR (shop_id,revision) = ({shop.ShopId},{shop.Revision})
                                    """)
            .ToListAsync(ct);
        var receipt = new ShopRegistrationReceiptV1(shop.EventId, shop.ShopId, shop.Revision, digest);
        if (prior.Count == 1
                && prior[0] == receipt)
        {
            return receipt;
        }

        var current = await db.Set<RegisteredShopRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.ShopId == shop.ShopId
                || persistedRow.ShopReference == shop.ShopReference))
            .Select(
                persistedRow => new Current(persistedRow.ShopId, persistedRow.ShopReference, (long)persistedRow.Revision))
            .ToListAsync(ct);
        if (prior.Count != 0
                || current.Any(row => row.ShopId != shop.ShopId
                || row.ShopReference != shop.ShopReference))
        {
            // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
            await db.Database.ExecuteSqlAsync(
                    $"""
                                        INSERT INTO public.shop_registration_conflicts (event_id,shop_id,revision,digest)
                                        VALUES ({shop.EventId},{shop.ShopId},{shop.Revision},{digest}) ON CONFLICT DO NOTHING
                                        """,
                    ct);
            await transaction.CommitAsync(ct);
            return null;
        }

        {
            var statementRow = CreateShopRegistrationInboxRecordForReceive(shop, digest);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        if (current.Count == 0
                || shop.Revision > current[0].Revision)
        {
            // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
            await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO public.registered_shops (shop_id,shop_reference,revision,name,city)
                    VALUES ({shop.ShopId},{shop.ShopReference},{shop.Revision},{shop.Name},{shop.City})
                    ON CONFLICT (shop_id) DO UPDATE SET revision=excluded.revision,name=excluded.name,city=excluded.city;
                    UPDATE public.shop_directory_cursor SET revision=revision+1 WHERE singleton
                    """,
                    ct);
        }

        await transaction.CommitAsync(ct);
        return receipt;
    }
#pragma warning restore CA1062

    private async Task LockAsync(ShopRegistrationV1 shop, CancellationToken ct)
    {
        // Every contender locks event, shop and reference in the same order, including cross-shop event collisions.
        foreach (var key in new[] { $"reg-event:{shop.EventId:D}", $"reg-shop:{shop.ShopId:D}", $"reg-code:{shop.ShopReference}" })
        {
            await db.AcquireHashedAdvisoryXactLockAsync(key, ct);
        }
    }

    private sealed record Current(Guid ShopId, string ShopReference, long Revision);
}
