using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Notifications;

/// <summary>
/// The provider preview of an account's licence notices, through a real provider session only. The answer is no-store
/// whatever it is; the persisted Support, Billing or Licensing Manager grant is re-read in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
public sealed class AdminLicenseNoticeController(ReadLicenseNoticesHandler handler) : ControllerBase
{
    [HttpGet("notifications")]
    public async Task<IResult> ReadPreviewAsync([FromRoute] Guid account, [FromQuery] Guid? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);

        var result = await handler.ReadProviderPreviewAsync(caller, account, after, HttpContext.RequestAborted);
        return result.IsError
            ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError)
            : Results.Json(result.Value);
    }
}
