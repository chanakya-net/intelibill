using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.PurchaseBasis;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/shops/current")]
public sealed class ShopPurchaseBasisController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpGet("purchase-basis")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denial)
        {
            return denial;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopPurchaseBasisDto>>(
            new GetShopPurchaseBasisQuery(ActiveShopId!.Value, UserId!.Value),
            ct);
        return result.ToActionResult(Ok);
    }

    [HttpPut("supplier-payable-basis")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public Task<IActionResult> SwitchPayableBasis(SupplierPayableBasisRequest request, CancellationToken ct) =>
        SwitchAsync(FinancialOperationType.SupplierPayableBasisSwitch, null, request.OperationKey, ct);

    [HttpPut("inventory-cost-basis")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public Task<IActionResult> SwitchCostBasis(InventoryCostBasisRequest request, CancellationToken ct) =>
        SwitchAsync(FinancialOperationType.InventoryCostBasisSwitch, request.EffectiveFrom, request.OperationKey, ct);

    private async Task<IActionResult> SwitchAsync(FinancialOperationType operation, DateOnly? date, string key, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denial)
        {
            return denial;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopPurchaseBasisDto>>(
            new SwitchShopPurchaseBasisCommand(ActiveShopId!.Value, UserId!.Value, operation, date, key, SessionClaims.TryRead(User)),
            ct);
        return result.ToActionResult(Ok);
    }
}

public sealed record SupplierPayableBasisRequest(string OperationKey);

public sealed record InventoryCostBasisRequest(DateOnly EffectiveFrom, string OperationKey);
