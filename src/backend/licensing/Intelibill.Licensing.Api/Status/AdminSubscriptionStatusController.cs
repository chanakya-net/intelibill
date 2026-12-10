using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Application.AdminIdentities;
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
    public async Task<IResult> ReadAccountAsync([FromRoute] Guid account, [FromQuery] Guid? after)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var query = new ReadAccountStatusQuery(caller, account, after);
        // No timeout argument: a local InvokeAsync applies none, so the request token alone can end the read.
        return Respond(await bus.InvokeAsync<ErrorOr<AccountSubscriptionStatusV1>>(query, HttpContext.RequestAborted));
    }

    private IResult Respond<T>(ErrorOr<T> result)
    {
        Response.Headers.CacheControl = "no-store";
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError) : Results.Json(result.Value);
    }
}
