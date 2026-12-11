using System.Globalization;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Parties;
using Intelibill.Application.Features.Shops.GstLookup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/shops/gst-lookup")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ShopGstLookupController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpPost]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    [RateLimit(Limit = 5, PeriodInMinutes = 1, BackoffMinutes = 1, Subject = RateLimitSubject.Account, FailClosed = true)]
    public async Task<IActionResult> Lookup([FromBody] ShopGstLookupRequest request, CancellationToken ct)
    {
        if ((CheckAuth() ?? CheckSession()) is { } rejected)
        {
            return rejected;
        }

        var query = new PrepareShopGstLookup(request.Gstin, SessionClaims.TryRead(User));
        var result = await Bus.InvokeAsync<ErrorOr<ShopGstLookupResult>>(query, ct);
        return ToLookupActionResult(result);
    }

    [HttpPost("/api/parties/gst-lookup")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [RateLimit(Limit = 5, PeriodInMinutes = 1, BackoffMinutes = 1, Subject = RateLimitSubject.Account, FailClosed = true)]
    public async Task<IActionResult> LookupParty([FromBody] PartyGstLookupRequest request, CancellationToken ct)
    {
        if ((CheckAuthAndShop() ?? CheckSession()) is { } rejected)
        {
            return rejected;
        }

        var query = new PreparePartyGstLookup(request.Gstin, request.PartyType, SessionClaims.TryRead(User));
        var result = await Bus.InvokeAsync<ErrorOr<ShopGstLookupResult>>(query, ct);
        return ToLookupActionResult(result);
    }

    private IActionResult ToLookupActionResult(ErrorOr<ShopGstLookupResult> result)
    {
        if (result.IsError && result.FirstError == Errors.Shop.GstLookupUnavailable)
        {
            return result.FirstError.ToUnavailableResult();
        }

        return result.ToActionResult(ToLookupResponse);
    }

    private IActionResult ToLookupResponse(ShopGstLookupResult result)
    {
        if (result is not ShopGstLookupPending pending)
        {
            return Ok(result);
        }

        Response.Headers.RetryAfter = pending.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        return Accepted(pending);
    }
}

public sealed record ShopGstLookupRequest(string? Gstin);

public sealed record PartyGstLookupRequest(string? Gstin, string? PartyType);
