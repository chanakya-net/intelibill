using System.Globalization;
using Intelibill.Application.Common.Audit;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Licensing;

public sealed class ShopEnforcementActivationSweep(
    ApplicationDbContext db,
    EntitlementProjectionStore projection,
    IOptionsMonitor<LicensingEnforcementOptions> enforcementOptions,
    TimeProvider clock,
    IAuditRecorder? auditRecorder = null,
    IAuditActorScope? auditActorScope = null)
{

    public async Task<int> ActivatePendingAsync(CancellationToken ct)
    {
        if (!enforcementOptions.CurrentValue.EnforcementEnabled)
        {
            return 0;
        }

        var pending = await db.PendingShopEnforcementActivations()
            .AsNoTracking()
            .Select(
                persistedRow => new PendingActivation((Guid)persistedRow.AccountId!, (Guid)persistedRow.ShopId!))
            .ToListAsync(ct);
        var activated = 0;
        foreach (var item in pending)
        {
            if (await ActivateOneAsync(item, ct))
            {
                activated++;
            }
        }

        return activated;
    }

#pragma warning disable CA1506 // Keep the existing scoped dependencies and transaction boundary.
    private async Task<bool> ActivateOneAsync(PendingActivation item, CancellationToken ct)
#pragma warning restore CA1506
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if ((await projection.EnterAsync(item.AccountId, item.ShopId, ct)).IsError)
            {
                return false;
            }

            var shop = await db.Set<ShopLicenseState>()
                .SingleOrDefaultAsync(row => row.ShopId == item.ShopId, ct);
            if (shop is null
                    || shop.AccountId != item.AccountId
                    || shop.EnforcementActivatedAt is not null)
            {
                return false;
            }

            var activated = shop.ActivateEnforcement(now);
            if (activated.IsError)
            {
                return false;
            }

            using var auditScope = auditActorScope?.UseService("licensing");
            auditRecorder?.Stage(
                    new StagedAuditEvent(
                    item.ShopId,
                    AuditActions.ShopEnforcementActivated,
                    AuditCategory.Settings,
                    new AuditEntityRef("ShopLicenseState", item.ShopId.ToString("D")),
                    Summary: new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["accountId"] = item.AccountId.ToString("D"),
                        ["activatedAt"] = now.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                        ["trigger"] = "ActivationSweep",
                    }));
            await db.SaveChangesAsync(ct);
            await db.Set<Intelibill.Infrastructure.Data.Records.EntitlementReconciliationRequestRecord>()
                .Where(row => row.ShopId == item.ShopId)
                .ExecuteUpdateAsync(
                    setters => setters
                .SetProperty(row => row.NextCheckAt, row => (row.NextCheckAt < now ? row.NextCheckAt : now)),
                    ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private sealed record PendingActivation(Guid AccountId, Guid ShopId);
}
