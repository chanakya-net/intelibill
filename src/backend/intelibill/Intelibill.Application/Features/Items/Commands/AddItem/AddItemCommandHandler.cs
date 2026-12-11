using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstApproval;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Items.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Items.Commands.AddItem;

public sealed class AddItemCommandHandler(
    IUserRepository userRepository,
    IItemRepository itemRepository,
    IShopRepository shopRepository,
    DefinitionCreationTransaction creation,
    TimeProvider clock,
    IGstFilingProfileReader? filingProfileReader = null,
    IBusinessClock? businessClock = null)
{
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<ItemDto>> HandleAsync(AddItemCommand command, CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
            return Errors.Auth.UserNotFound;

        var actorMembership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (actorMembership is null)
            return Errors.Shop.MembershipNotFound;

        if (actorMembership.Role is not (ShopRole.Owner or ShopRole.Manager))
            return Errors.Item.UserIsNotOwnerOrManager;

        return await creation.RunAsync<ItemDto>(command.Session, (lease, ct) =>
            lease.Decision.EnforcedDenial() is { } denial
                ? Task.FromResult<ErrorOr<ItemDto>>(denial)
                : AddDefinitionAsync(command, ct), cancellationToken);
    }

    private async Task<ErrorOr<ItemDto>> AddDefinitionAsync(AddItemCommand command, CancellationToken cancellationToken)
    {
        var normalizedBarcode = command.Barcode.Trim();
        var existingBarcode = await itemRepository.GetByBarcodeAsync(command.ActiveShopId, normalizedBarcode, cancellationToken);
        if (existingBarcode is not null)
            return Errors.Item.BarcodeAlreadyExists;

        var normalizedName = command.Name.Trim();
        var existingName = await itemRepository.GetByNameAsync(command.ActiveShopId, normalizedName, cancellationToken);
        if (existingName is not null)
            return Errors.Item.NameAlreadyExists;

        var shop = await shopRepository.GetByIdAsync(command.ActiveShopId, cancellationToken);
        if (shop is null)
            return Errors.Shop.ShopNotFound;

        var noGst = SalesGstPolicy.From(shop.TaxRegime) == SalesGstMode.NoGst;

        var item = Item.Create(
            command.ActiveShopId,
            normalizedName,
            command.Description,
            command.Uom,
            normalizedBarcode,
            command.IsActive,
            command.ActorUserId,
            noGst ? null : command.HsnCode,
            noGst ? 0m : command.DefaultTaxRatePercent,
            defaultTaxIncluded: false,
            quantityScale: command.QuantityScale,
            supplyClass: noGst ? GstSupplyClass.Taxable : command.SupplyClass);

        if (shop.GstConversionRevision is { } conversionRevision && !noGst)
        {
            var minHsnDigits = filingProfileReader is not null && businessClock is not null
                ? await GstGapRules.ResolveMinimumHsnDigitsAsync(shop, filingProfileReader, businessClock, cancellationToken)
                : shop.TaxRegime == TaxRegime.Regular ? (shop.EInvoiceStatus == EInvoiceStatus.Exempt ? 6 : 4) : (int?)null;
            if (!SingleSellableGstApprovalService.ValidateTaxRule(
                shop.TaxRegime,
                item.HsnCode,
                item.SupplyClass,
                item.DefaultTaxRatePercent,
                minHsnDigits).IsError)
            {
                item.ApproveSalesGst(conversionRevision, command.ActorUserId, clock.GetUtcNow());
            }
        }

        await itemRepository.AddAsync(item, cancellationToken);

        return new ItemDto(
            item.Id,
            item.Name,
            item.Barcode,
            item.Description,
            item.Uom,
            item.IsActive,
            CurrentStock: 0m,
            UnitPrice: null,
            StockValueAtSalesPrice: 0m,
            ReorderLevel: 0m,
            StockStatus: item.IsActive ? "critical" : "inactive",
            item.HsnCode,
            item.DefaultTaxRatePercent,
            item.DefaultTaxIncluded,
            item.UnitCode,
            item.QuantityScale,
            item.SupplyClass);
    }
}
