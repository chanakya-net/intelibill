using Intelibill.Api.Extensions;
using Intelibill.Api.Filters;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstApproval;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed record ApproveItemSalesGstHttpRequest(
    uint ExpectedItemVersion,
    int ExpectedActivationRevision,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal DefaultTaxRatePercent,
    GstCataloguePricePolicy PricePolicy = GstCataloguePricePolicy.KeepSellingPrice,
    IReadOnlyList<ApproveLotGstOverride>? LotOverrides = null);

public sealed record ApproveServiceSalesGstHttpRequest(
    uint ExpectedServiceVersion,
    int ExpectedActivationRevision,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal TaxRatePercent,
    GstCataloguePricePolicy PricePolicy = GstCataloguePricePolicy.KeepSellingPrice,
    decimal? Price = null);

public sealed partial class ShopsController
{
    [HttpGet("{shopId:guid}/gst-approval/pending")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<IActionResult> GetPendingGstApprovals(
        Guid shopId,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<PendingGstApprovalSummaryDto>>(
            new GetPendingGstApprovalQuery(UserId!.Value, shopId, limit) { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{shopId:guid}/gst-approval/items/{itemId:guid}")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> ApproveItemSalesGst(
        Guid shopId,
        Guid itemId,
        [FromBody] ApproveItemSalesGstHttpRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ApproveSellableResultDto>>(
            new ApproveItemSalesGstCommand(
                UserId!.Value,
                shopId,
                new ApproveItemGstRequest(
                    itemId,
                    request.ExpectedItemVersion,
                    request.ExpectedActivationRevision,
                    request.HsnCode,
                    request.SupplyClass,
                    request.DefaultTaxRatePercent,
                    request.PricePolicy,
                    request.LotOverrides))
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{shopId:guid}/gst-approval/services/{serviceId:guid}")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> ApproveServiceSalesGst(
        Guid shopId,
        Guid serviceId,
        [FromBody] ApproveServiceSalesGstHttpRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ApproveSellableResultDto>>(
            new ApproveServiceSalesGstCommand(
                UserId!.Value,
                shopId,
                new ApproveServiceGstRequest(
                    serviceId,
                    request.ExpectedServiceVersion,
                    request.ExpectedActivationRevision,
                    request.HsnCode,
                    request.SupplyClass,
                    request.TaxRatePercent,
                    request.PricePolicy,
                    request.Price))
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062
}
