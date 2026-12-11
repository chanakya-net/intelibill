using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

internal sealed record ClaimedGstCatalogueScan(Guid ShopId, Guid ScanId, int AttemptCount, DateTimeOffset LeaseExpiresAt);

internal sealed class GstCatalogueScanClaimer(
    ApplicationDbContext db,
    ITenantWriteScope tenantScope,
    IOptions<GstCatalogueScanOptions> options,
    TimeProvider clock)
{
    private const int ShopPageSize = 100;

    public async Task<ClaimedGstCatalogueScan?> TryClaimNextAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var afterShopId = Guid.Empty;
        while (true)
        {
            var shops = await db.ClaimableGstCatalogueScanShops(now, afterShopId)
                .Where(row => row.ShopId != null)
                .Select(row => row.ShopId!.Value)
                .ToListAsync(ct);

            if (shops.Count == 0)
            {
                return null;
            }

            foreach (var shopId in shops)
            {
                var claimed = await TryClaimForShopAsync(shopId, now, ct);
                if (claimed is not null)
                {
                    return claimed;
                }
            }

            if (shops.Count < ShopPageSize)
            {
                return null;
            }

            afterShopId = shops[^1];
        }
    }

    private async Task<ClaimedGstCatalogueScan?> TryClaimForShopAsync(Guid shopId, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await tenantScope.EnterAsync(shopId, ct);

        var scan = await db.GstCatalogueScans
            .Where(s => s.ShopId == shopId
                && (s.Status == GstCatalogueScanStatus.Queued
                    || (s.Status == GstCatalogueScanStatus.Running && s.LeaseExpiresAt <= now)))
            .OrderBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Take(1)
            .ForUpdateSkipLocked()
            .FirstOrDefaultAsync(ct);

        if (scan is null)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }

        var leaseUntil = now.AddSeconds(options.Value.LeaseDurationSeconds);
        scan.Claim(leaseUntil);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new ClaimedGstCatalogueScan(shopId, scan.Id, scan.AttemptCount, leaseUntil);
    }
}
