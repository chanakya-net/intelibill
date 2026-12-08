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
            return 0;

        var pending = await db.Database.SqlQuery<PendingActivation>(
            $"SELECT account_id, shop_id FROM public.pending_shop_enforcement_activations()").ToListAsync(ct);
        var activated = 0;
        foreach (var item in pending)
        {
            if (await ActivateOneAsync(item, ct))
                activated++;
        }

        return activated;
    }

    private async Task<bool> ActivateOneAsync(PendingActivation item, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if ((await projection.EnterAsync(item.AccountId, item.ShopId, ct)).IsError)
                return false;

            var shop = await db.Set<ShopLicenseState>().SingleOrDefaultAsync(row => row.ShopId == item.ShopId, ct);
            if (shop is null || shop.AccountId != item.AccountId || shop.EnforcementActivatedAt is not null)
                return false;

            var activated = shop.ActivateEnforcement(now);
            if (activated.IsError)
                return false;

            using var auditScope = auditActorScope?.UseService("licensing");
            auditRecorder?.Stage(new StagedAuditEvent(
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
            await db.Database.ExecuteSqlAsync($"""
                UPDATE public.entitlement_reconciliation_requests
                SET next_check_at = LEAST(next_check_at, {now})
                WHERE shop_id = {item.ShopId}
                """, ct);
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
