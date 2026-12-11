using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Reporting;

/// <summary>
/// Provider billing lookups through a real provider session only. Each is a POST from the provider console: origin and
/// CSRF are checked, then the session, then the bounded body is read; the live grant is re-read in the handler.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
public sealed class BillingLookupController(AdminSignInHttp http, IMessageBus bus) : ControllerBase
{
    [HttpPost("lookups/descriptors")]
    public async Task<IResult> ReadDescriptorsAsync()
    {
        Response.Headers.CacheControl = "no-store";
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (ProviderConsoleRequests.Caller(HttpContext) is not { } caller)
        {
            return ProviderConsoleRequests.SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<BillingDescriptorRequest>(HttpContext, 16384);
        if (body.Refusal is { } invalid)
        {
            return invalid;
        }

        var query = new ReadBillingDescriptorsQuery(caller, body.Value);
        return ProviderConsoleRequests.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<BillingDescriptorPage>>(query, HttpContext.RequestAborted));
    }

    [HttpPost("lookups/billing-accounts")]
    public Task<IResult> ReadBillingAccountsAsync() => ReadAsync("accounts", null);

    [HttpPost("accounts/{account:guid}/lookups/orders")]
    public Task<IResult> ReadOrdersAsync([FromRoute] Guid account) => ReadAsync("orders", account);

    [HttpPost("accounts/{account:guid}/lookups/shops")]
    public Task<IResult> ReadShopsAsync([FromRoute] Guid account) => ReadAsync("shops", account);

    private async Task<IResult> ReadAsync(
        string kind,
        Guid? account)
    {
        Response.Headers.CacheControl = "no-store";
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (ProviderConsoleRequests.Caller(HttpContext) is not { } caller)
        {
            return ProviderConsoleRequests.SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<BillingLookupRequestV1>(HttpContext, BillingLookupsV1.MaxRequestBytes);
        if (body.Refusal is { } invalid)
        {
            return invalid;
        }

        var query = new ReadProviderBillingLookupQuery(caller, kind, account, body.Value);
        return ProviderConsoleRequests.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<BillingLookupPageV1>>(query, HttpContext.RequestAborted));
    }
}
