using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Reporting;

/// <summary>
/// Provider billing lookups through a real provider session only. Each is a POST from the provider console: origin and
/// CSRF are checked, then the session, then the bounded body is read; the live grant is re-read in the handler.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
public sealed class BillingLookupController(AdminSignInHttp http, BillingLookupQuery service) : ControllerBase
{
    [HttpPost("lookups/descriptors")]
    public async Task<IResult> ReadDescriptorsAsync()
    {
        Response.Headers.CacheControl = "no-store";
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused)
            return refused;
        if (AdminManualPaymentEndpoints.Caller(HttpContext) is not { } caller)
            return AdminManualPaymentEndpoints.SessionEnded(HttpContext);
        var body = await CatalogueDraftEndpoints.ReadAsync<BillingDescriptorRequest>(HttpContext, 16384);
        return body.Refusal ?? AdminManualPaymentEndpoints.Respond(HttpContext,
            await service.DescriptorsAsync(caller, body.Value, HttpContext.RequestAborted));
    }

    [HttpPost("lookups/billing-accounts")]
    public Task<IResult> ReadBillingAccountsAsync() => ReadAsync("accounts", null);

    [HttpPost("accounts/{account:guid}/lookups/orders")]
    public Task<IResult> ReadOrdersAsync([FromRoute] Guid account) => ReadAsync("orders", account);

    [HttpPost("accounts/{account:guid}/lookups/shops")]
    public Task<IResult> ReadShopsAsync([FromRoute] Guid account) => ReadAsync("shops", account);

    private async Task<IResult> ReadAsync(string kind, Guid? account)
    {
        Response.Headers.CacheControl = "no-store";
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused)
            return refused;
        if (AdminManualPaymentEndpoints.Caller(HttpContext) is not { } caller)
            return AdminManualPaymentEndpoints.SessionEnded(HttpContext);
        var body = await CatalogueDraftEndpoints.ReadAsync<BillingLookupRequestV1>(HttpContext, BillingLookupsV1.MaxRequestBytes);
        return body.Refusal ?? AdminManualPaymentEndpoints.Respond(HttpContext,
            await service.ProviderAsync(caller, kind, account, body.Value, HttpContext.RequestAborted));
    }
}
