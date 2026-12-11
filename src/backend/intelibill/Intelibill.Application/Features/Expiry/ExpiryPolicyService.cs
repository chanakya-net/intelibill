using System.Globalization;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.Setup;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Expiry;

public sealed class ExpiryPolicyService(
    IExpiryPolicyRepository policies,
    IShopRepository shops,
    IExpiryPolicyFence fence,
    IUnitOfWork unitOfWork,
    IBusinessClock clock,
    ShopSetupAccess access,
    IAuditRecorder? auditRecorder = null)
{
    public async Task<ErrorOr<ExpiryPolicyStateDto>> ReadAsync(Guid shopId, Guid actor, Guid? itemId, CancellationToken ct)
    {
        if (await shops.GetActiveRoleAsync(actor, shopId, ct) is null)
        {
            return Errors.Expiry.MembershipRequired;
        }

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var locked = await fence.AcquireAsync(shopId, false, ct);
            if (locked.IsError)
            { await unitOfWork.RollbackTransactionAsync(ct); return locked.Errors; }
            var result = await ReadLockedAsync(shopId, itemId, ct);
            await unitOfWork.CommitTransactionAsync(ct);
            return result;
        }
        catch { await unitOfWork.RollbackTransactionAsync(ct); throw; }
    }

    private async Task<ErrorOr<ExpiryPolicyStateDto>> ReadLockedAsync(Guid shopId, Guid? itemId, CancellationToken ct)
    {
        if (itemId.HasValue && !await policies.ItemExistsAsync(shopId, itemId.Value, ct))
        {
            return Errors.Expiry.ItemNotFound;
        }

        var state = await policies.GetStateAsync(shopId, ct);
        var defaults = await policies.GetLatestRevisionAsync(shopId, null, null, ct);
        var initial = await policies.GetInitialRevisionAsync(shopId, ct);
        if (state is null
            || defaults?.Policy is null
                || !defaults.Policy.IsValid()
                    || defaults.CatalogVersion != state.DefaultPolicyVersion
                        || initial?.Policy != Intelibill.Domain.ValueObjects.ExpiryPolicy.Default
                            || initial.ItemId is not null || initial.PreFeatureBaseline != state.PreFeatureBaseline)
        {
            return Errors.Expiry.HistoryUnknown;
        }

        var item = itemId.HasValue ? await policies.GetLatestRevisionAsync(shopId, itemId.Value, null, ct) : null;
        var effective = item?.Policy ?? defaults.Policy;
        if (!effective.IsValid() || effective.Version > state.CatalogVersion)
        {
            return Errors.Expiry.HistoryUnknown;
        }

        return new ExpiryPolicyStateDto(defaults.Policy, item?.Policy, effective, state.CatalogVersion);
    }

#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public async Task<ErrorOr<ExpiryPolicyStateDto>> UpdateAsync(Guid shopId, Guid actor, Guid? itemId,
        ExpiryPolicyUpdateRequest request, SessionClaims? session, CancellationToken ct)
    {
        if (session?.ActiveShopId != shopId || !await access.IsLiveAsync(session, actor, ct) ||
            await shops.GetActiveRoleAsync(actor, shopId, ct) != ShopRole.Owner)
        {
            return Errors.Expiry.OwnerRequired;
        }

        if (request.ExpectedCatalogVersion <= 0)
        {
            return Errors.Expiry.PolicyVersionConflict;
        }

        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500)
        {
            return Errors.Expiry.ReasonRequired;
        }

        if ((!itemId.HasValue && request.Policy is null) || request.Policy is not null && !request.Policy.ToPolicy(1).IsValid())
        {
            return Errors.Expiry.PolicyInvalid;
        }

        await unitOfWork.BeginTransactionAsync(ct);
        var committed = false;
        try
        {
            var lease = await access.EnterAsync(shopId, LicenceAction.OperationalCapacity, ct);
            if (lease.IsError)
            {
                return lease.Errors;
            }
            // Sign-out, rescope, account and role changes all lock this row, so they serialize with the write.
            if (await access.LockActorAsync(actor, forShare: true, ct) is not null)
            {
                return Errors.Expiry.PolicyBusy;
            }

            if (!await access.IsLiveAsync(session, actor, ct) ||
                await shops.GetActiveRoleAsync(actor, shopId, ct) != ShopRole.Owner)
            {
                return Errors.Expiry.OwnerRequired;
            }

            var locked = await fence.AcquireAsync(shopId, true, ct);
            if (locked.IsError)
            {
                return locked.Errors;
            }

            if (ShopSetupAccess.Denial(lease.Value.CurrentDecision()) is { } denial)
            {
                return denial;
            }

            var result = await UpdateLockedAsync(shopId, actor, itemId, request, lease.Value, ct);
            if (result.IsError)
            {
                return result;
            }

            await unitOfWork.CommitTransactionAsync(ct);
            committed = true;
            return result;
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                unitOfWork.ClearChanges();
            }
        }
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ExpiryPolicyStateDto>> UpdateLockedAsync(Guid shopId, Guid actor, Guid? itemId,
        ExpiryPolicyUpdateRequest request, ShopLicenceLease lease, CancellationToken ct)
    {
        var before = await ReadLockedAsync(shopId, itemId, ct);
        if (before.IsError)
        {
            return before.Errors;
        }

        var state = (await policies.GetStateAsync(shopId, ct))!;
        if (state.CatalogVersion != request.ExpectedCatalogVersion)
        {
            return Errors.Expiry.PolicyVersionConflict;
        }

        if (ShopSetupAccess.Denial(lease.CurrentDecision()) is { } denial)
        {
            return denial;
        }

        var version = state.Advance(!itemId.HasValue);
        var revision = ExpiryPolicyRevision.Create(
            shopId,
            itemId,
            version,
            request.Policy?.ToPolicy(version),
            actor,
            request.Reason,
            clock.UtcNow);
        await policies.AddRevisionAsync(revision, ct);
        auditRecorder?.Stage(new StagedAuditEvent(
            shopId,
            AuditActions.ExpiryPolicyRevised,
            AuditCategory.Settings,
            new AuditEntityRef("ExpiryPolicy", revision.Id.ToString("D")),
            Summary: new Dictionary<string, string?>
            {
                ["catalogVersion"] = version.ToString(CultureInfo.InvariantCulture),
                ["scope"] = itemId.HasValue ? "Item" : "ShopDefault",
                ["itemId"] = itemId?.ToString("D"),
                ["mode"] = revision.Mode?.ToString(),
                ["expiryRequired"] = revision.ExpiryRequired?.ToString(),
                ["warningDays"] = revision.WarningDays?.ToString(CultureInfo.InvariantCulture),
            }));
        await unitOfWork.SaveChangesAsync(ct);
        return await ReadLockedAsync(shopId, itemId, ct);
    }

    public async Task<ErrorOr<ExpiryReadinessDto>> ReadinessAsync(Guid shopId, Guid actor, int page, int pageSize, CancellationToken ct)
    {
        if (await shops.GetActiveRoleAsync(actor, shopId, ct) is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Expiry.ManagerRequired;
        }

        if (page <= 0 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue)
        {
            return Errors.Expiry.PageInvalid;
        }

        var shop = await shops.GetByIdAsync(shopId, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var locked = await fence.AcquireAsync(shopId, false, ct);
            if (locked.IsError)
            { await unitOfWork.RollbackTransactionAsync(ct); return locked.Errors; }
            var policy = await ReadLockedAsync(shopId, null, ct);
            if (policy.IsError)
            { await unitOfWork.RollbackTransactionAsync(ct); return policy.Errors; }
            var date = clock.Today(shop.BusinessTimeZoneId);
            var result = await policies.GetReadinessAsync(shopId, date, page, pageSize, ct);
            await unitOfWork.CommitTransactionAsync(ct);
            return new ExpiryReadinessDto(date, policy.Value.CatalogVersion, page, pageSize, result);
        }
        catch { await unitOfWork.RollbackTransactionAsync(ct); throw; }
    }
}
