using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Audit;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Administrator capabilities, for a live Platform Owner only. A refused caller is audited as AdminCapabilitiesDenied;
/// a change must also pass the console's origin and CSRF gate, and reads its own bounded JSON body.
/// </summary>
[Route("api/admin/users")]
[Authorize(Policy = ProviderSessions.CapabilityPolicy)]
[AuditDenial(BootstrapAuditAction.AdminCapabilitiesDenied)]
public sealed class AdminCapabilitiesController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const int MaxRequestBytes = 4096;

    [HttpGet]
    public async Task<IResult> ListAsync([FromQuery] Guid? cursor)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var query = new ListAdminCapabilitiesQuery(caller, cursor);
        var result = await bus.InvokeAsync<ErrorOr<AdminCapabilitiesPage>>(query, HttpContext.RequestAborted);
        return result.IsError ? Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPut("{adminId:guid}/capabilities")]
    public async Task<IResult> UpdateAsync([FromRoute] Guid adminId)
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || ProviderSessions.ReadCaller(User) is not { } caller
            || !http.AcceptsMutation(HttpContext, origin))
        {
            await AdminAuditAccessDeniedHandler.RecordAsync(HttpContext, BootstrapAuditAction.AdminCapabilitiesDenied,
                AuditReason.RequestRejected);
            return InvitationRequestGate.Refused(HttpContext);
        }

        if (Request.ContentLength > MaxRequestBytes)
            return BootstrapHttp.Problem(HttpContext, 413, "Admin.RequestTooLarge", "The request is too large.");
        if (HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = MaxRequestBytes;

        var request = await ReadAsync(HttpContext);
        var command = new UpdateAdminCapabilitiesCommand(caller, adminId, request);
        // The change ran to completion behind Minimal API whatever the client did: it still ignores the request token.
        var result = await bus.InvokeAsync<ErrorOr<AdminCapabilitiesRow>>(command, CancellationToken.None);
        return result.IsError ? Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    private static async Task<AdminCapabilityUpdate?> ReadAsync(HttpContext context)
    {
        if (!context.Request.HasJsonContentType()) return null;
        try
        {
            return await context.Request.ReadFromJsonAsync<AdminCapabilityUpdate>(context.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Problem(HttpContext context, Error error) =>
        BootstrapHttp.Problem(context, error.Type switch
        {
            ErrorType.Unauthorized => 401,
            ErrorType.Forbidden => 403,
            ErrorType.NotFound => 404,
            ErrorType.Conflict => 409,
            ErrorType.Failure => 503,
            _ => 400,
        }, error.Code, error.Description);
}
