using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Status;

/// <summary>
/// Provider status reads through a real provider session only (never the local fixture scheme). The persisted
/// Support/Billing/Licensing Manager grant is re-read under lock in the handler; handler answers are no-store.
/// </summary>
[Route("api/admin/accounts/{account:guid}")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
public sealed class AdminSubscriptionStatusController(IMessageBus bus) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IResult> ReadAccountAsync(
        [FromRoute] Guid account,
        [FromQuery] Guid? after)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadAccountStatusQuery(caller, account, after);
        // No timeout argument: a local InvokeAsync applies none, so the request token alone can end the read.
        return Respond(await bus.InvokeAsync<ErrorOr<AccountSubscriptionStatusV1>>(query, HttpContext.RequestAborted));
    }

    [HttpGet("closures")]
    public async Task<IResult> ReadClosuresAsync([FromRoute] Guid account)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadAccountClosuresQuery(caller, account);
        return Respond(await bus.InvokeAsync<ErrorOr<ProviderClosureV1[]>>(query, HttpContext.RequestAborted));
    }

    /// <summary>Observed device contact and known offline permission; Support, Licensing Manager or Security only.</summary>
    [HttpGet("device-permits")]
    public async Task<IResult> ReadDevicePermitsAsync(
        [FromRoute] Guid account,
        [FromQuery] Guid? shop,
        [FromQuery] string? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadDevicePermitsQuery(caller, account, shop, after);
        return Respond(await bus.InvokeAsync<ErrorOr<AccountDevicePermits>>(query, HttpContext.RequestAborted));
    }

    [HttpGet("subscriptions/{term:guid}/cancellation")]
    public async Task<IResult> ReadCancellationAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromQuery] Guid? after)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadSubscriptionCancellationQuery(caller, account, term, after);
        return Respond(await bus.InvokeAsync<ErrorOr<SubscriptionCancellationDetailV1>>(query, HttpContext.RequestAborted));
    }

    [HttpGet("shops/{shop:guid}/status")]
    public async Task<IResult> ReadShopAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid shop)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadShopStatusQuery(caller, account, shop);
        return Respond(await bus.InvokeAsync<ErrorOr<ShopSubscriptionStatusV1>>(query, HttpContext.RequestAborted));
    }

    private IResult Respond<T>(ErrorOr<T> result)
    {
        Response.Headers.CacheControl = "no-store";
        return result.IsError ? LicensingProblems.Problem(HttpContext, result.FirstError) : Results.Json(result.Value);
    }
}
