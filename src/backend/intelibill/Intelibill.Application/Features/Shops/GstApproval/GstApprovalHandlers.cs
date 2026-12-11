using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.GstApproval;

public sealed record GetPendingGstApprovalQuery(Guid UserId, Guid ShopId, int Limit = 50)
{
    public SessionClaims? Session { get; init; }
}

public sealed record ApproveItemSalesGstCommand(
    Guid UserId,
    Guid ShopId,
    ApproveItemGstRequest Request)
{
    public SessionClaims? Session { get; init; }
}

public sealed record ApproveServiceSalesGstCommand(
    Guid UserId,
    Guid ShopId,
    ApproveServiceGstRequest Request)
{
    public SessionClaims? Session { get; init; }
}

public sealed class GetPendingGstApprovalQueryHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IItemRepository items,
    IInventoryBatchRepository batches,
    IServiceRepository services,
    IGstFilingProfileReader filingProfileReader,
    IBusinessClock businessClock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public Task<ErrorOr<PendingGstApprovalSummaryDto>> HandleAsync(
        GetPendingGstApprovalQuery query,
        CancellationToken ct)
    {
        var limit = Math.Clamp(query.Limit, 1, 200);
        return access.ReadAsync<PendingGstApprovalSummaryDto, PendingGstApprovalSummaryDto>(
            query.Session,
            query.UserId,
            query.ShopId,
            async (role, token) =>
            {
                if (role != ShopRole.Owner)
                {
                    return (ErrorOr<PendingGstApprovalSummaryDto>)Errors.Shop.UserIsNotOwner;
                }

                var shop = await shops.GetByIdAsync(query.ShopId, token);
                if (shop is null)
                {
                    return Errors.Shop.ShopNotFound;
                }

                var minHsnDigits = await GstGapRules.ResolveMinimumHsnDigitsAsync(
                    shop,
                    filingProfileReader,
                    businessClock,
                    token);

                if (shop.GstConversionRevision is null
                    || shop.TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
                {
                    return new PendingGstApprovalSummaryDto(
                        shop.TaxProfileRevision,
                        shop.GstConversionRevision,
                        shop.TaxRegime,
                        minHsnDigits,
                        0,
                        0,
                        [],
                        []);
                }

                var activeItems = (await items.FindAsync(i => i.ShopId == shop.Id && i.IsActive, token))
                    .Where(i => shop.RequiresSalesGstReviewFor(i.SalesGstApprovedRevision))
                    .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(i => i.Id)
                    .ToList();

                var activeServices = (await services.FindAsync(s => s.ShopId == shop.Id && s.IsActive, token))
                    .Where(s => shop.RequiresSalesGstReviewFor(s.SalesGstApprovedRevision))
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s.Id)
                    .ToList();

                var itemDtos = await BuildPendingItemsAsync(shop.Id, activeItems, limit, token);
                var serviceDtos = activeServices.Take(limit)
                    .Select(s => new PendingGstServiceDto(
                        s.Id, s.Code, s.Name, s.Price, s.HsnCode, s.SupplyClass,
                        s.TaxRatePercent, s.TaxIncluded, s.Version, s.SalesGstApprovedRevision))
                    .ToList();

                return new PendingGstApprovalSummaryDto(
                    shop.TaxProfileRevision, shop.GstConversionRevision, shop.TaxRegime, minHsnDigits,
                    activeItems.Count, activeServices.Count, itemDtos, serviceDtos);
            },
            (summary, _) => summary,
            ct);
    }
#pragma warning restore CA1062

    private async Task<List<PendingGstItemDto>> BuildPendingItemsAsync(
        Guid shopId,
        List<Domain.Entities.Item> activeItems,
        int limit,
        CancellationToken token)
    {
        var itemDtos = new List<PendingGstItemDto>();
        foreach (var item in activeItems.Take(limit))
        {
            var itemBatches = (await batches.GetByItemAsync(shopId, item.Id, token))
                .Where(b => !b.IsVoided)
                .OrderBy(b => b.BatchNumber, StringComparer.Ordinal)
                .ThenBy(b => b.Id)
                .Select(b => new PendingGstLotDto(
                    b.Id, b.BatchNumber, b.Quantity, b.SalesPrice, b.Mrp,
                    b.TaxRatePercent, b.TaxIncluded, b.Version))
                .ToList();

            itemDtos.Add(new PendingGstItemDto(
                item.Id, item.Name, item.Barcode, item.Uom, item.HsnCode, item.SupplyClass,
                item.DefaultTaxRatePercent, item.DefaultTaxIncluded, item.Version,
                item.SalesGstApprovedRevision, itemBatches));
        }

        return itemDtos;
    }
}

public sealed class ApproveItemSalesGstCommandHandler(
    ShopSetupAccess access,
    SingleSellableGstApprovalService approvalService,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    IShopUpdatesNotifier updates)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<ApproveSellableResultDto>> HandleAsync(
        ApproveItemSalesGstCommand command,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = await access.WriteAsync<ApproveSellableResultDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var staged = await approvalService.StageItemApprovalAsync(shop, command.UserId, command.Request, now, token);
                if (staged.IsError)
                {
                    return staged.Errors;
                }

                try
                {
                    await unitOfWork.SaveChangesAsync(token);
                }
                catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
                {
                    return Errors.GstApproval.SellableVersionConflict;
                }

                return staged.Value.ToDto();
            },
            ct);

        if (!result.IsError)
        {
            await updates.NotifyShopUpdateAsync("ShopTaxProfileChanged", command.ShopId, [], now, CancellationToken.None);
        }

        return result;
    }
#pragma warning restore CA1062
}

public sealed class ApproveServiceSalesGstCommandHandler(
    ShopSetupAccess access,
    SingleSellableGstApprovalService approvalService,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    IShopUpdatesNotifier updates)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<ApproveSellableResultDto>> HandleAsync(
        ApproveServiceSalesGstCommand command,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = await access.WriteAsync<ApproveSellableResultDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var staged = await approvalService.StageServiceApprovalAsync(shop, command.UserId, command.Request, now, token);
                if (staged.IsError)
                {
                    return staged.Errors;
                }

                try
                {
                    await unitOfWork.SaveChangesAsync(token);
                }
                catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
                {
                    return Errors.GstApproval.SellableVersionConflict;
                }

                return staged.Value.ToDto();
            },
            ct);

        if (!result.IsError)
        {
            await updates.NotifyShopUpdateAsync("ShopTaxProfileChanged", command.ShopId, [], now, CancellationToken.None);
        }

        return result;
    }
#pragma warning restore CA1062
}
