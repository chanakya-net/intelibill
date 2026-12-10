using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Application.Registrations;
using Intelibill.Licensing.Infrastructure.Registrations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Entitlements;

/// <summary>
/// The provider's registered shop search, through a real provider session holding the registration read capability: origin
/// and CSRF are checked, then the session, then the bounded body is read; the live grant is re-read by the lookup.
/// </summary>
[Route("api/admin/lookups/registered-shops")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
[Authorize(Policy = ProviderSessions.ShopRegistrationReadPolicy)]
public sealed class RegisteredShopLookupController(AdminSignInHttp http, RegisteredShopLookup directory) : ControllerBase
{
    private const int BodyLimit = 4096;

    [HttpPost]
    public async Task<IResult> SearchAsync()
    {
        Response.Headers.CacheControl = "no-store";
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused)
            return refused;
        if (AdminManualPaymentEndpoints.Caller(HttpContext) is not { } caller)
            return AdminManualPaymentEndpoints.SessionEnded(HttpContext);
        var body = await CatalogueDraftEndpoints.ReadAsync<RegisteredShopRequest>(HttpContext, BodyLimit);
        if (body.Refusal is { } invalid)
            return invalid;
        return AdminManualPaymentEndpoints.Respond(HttpContext,
            await directory.ReadAsync(caller, body.Value, HttpContext.RequestAborted));
    }
}
