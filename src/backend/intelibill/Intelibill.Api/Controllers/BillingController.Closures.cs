using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed partial class BillingController
{
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on closures.
    [HttpGet("/api/licensing/shops/{shopId:guid}/reopening-requests")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> ReopeningTargets(Guid shopId, [FromServices] IMerchantShopClosures closures,
        CancellationToken ct) => ReadCaller() is { } caller
            ? ClosureResponse(await closures.ReopeningTargetsAsync(caller, shopId, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on closures.
    [HttpPost("/api/licensing/shops/{shopId:guid}/reopening-requests/{closure:guid}")]
    [RequestSizeLimit(2048)]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GiveReopeningConsent(Guid shopId, Guid closure, ReopeningConsentInputV1 input,
        [FromServices] IMerchantShopClosures closures, CancellationToken ct) => ReadCaller() is { } caller
            ? ClosureResponse(await closures.GiveReopeningConsentAsync(caller, shopId, closure, input, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on closures.
    [HttpGet("/api/licensing/shops/{shopId:guid}/closure-preview")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> ShopClosurePreview(Guid shopId, [FromServices] IMerchantShopClosures closures,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await closures.PreviewAsync(caller, shopId, ct);
        if (result.IsError)
        {
            return Failure(result.FirstError);
        }

        if (HttpContext.Features.Get<IHttpResponseBodyFeature>() is SuspensionResponseBodyFeature guarded)
        {
            guarded.RequireOwner(caller.AccessExpiry, result.Value.OwnerVersion);
        }

        return Ok(result.Value);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on closures.
    [HttpPost("/api/licensing/shops/{shopId:guid}/closure")]
    [RequestSizeLimit(ShopClosuresV1.BodyLimit)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> CloseShop(Guid shopId, [FromBody] ShopClosureConfirmationV1 confirmation,
        [FromServices] IMerchantShopClosures closures, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await closures.CloseAsync(caller, shopId, confirmation, ct);
        return result.IsError ? Failure(result.FirstError) : Ok(result.Value);
    }
#pragma warning restore CA1062
}
