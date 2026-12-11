using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Notifications;

/// <summary>
/// The provider preview of an account's licence notices, through a real provider session only. The answer is no-store
/// whatever it is; the persisted Support, Billing or Licensing Manager grant is re-read in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
public sealed class AdminLicenseNoticeController(IMessageBus bus) : ControllerBase
{
    [HttpGet("notifications")]
    public async Task<IResult> ReadPreviewAsync(
        [FromRoute] Guid account,
        [FromQuery] Guid? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadProviderLicenseNoticesQuery(caller, account, after);
        var result = await bus.InvokeAsync<ErrorOr<ProviderNotificationsPageV1>>(query, HttpContext.RequestAborted);
        return result.IsError
            ? LicensingProblems.Problem(
                HttpContext,
                result.FirstError)
            : Results.Json(result.Value);
    }
}
