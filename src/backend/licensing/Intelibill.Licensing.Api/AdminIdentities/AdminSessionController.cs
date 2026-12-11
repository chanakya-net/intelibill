using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// The signed-in administrator's own device sessions (list and revoke) and sign-out (anonymous: whatever the browser
/// still holds is ended, and both session cookies are cleared).
/// </summary>
[Route("api/admin")]
public sealed class AdminSessionController(AdminSignInHttp http, AdminAccessTokens tokens, IMessageBus bus) : ControllerBase
{
    private const int MaxRevokeBytes = 1024;

    [HttpGet("sessions")]
    [Authorize(Policy = ProviderSessions.DevicePolicy)]
    public async Task<IResult> ListAsync()
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = Request.Query;
        if (query.Any(pair => (pair.Key != "pageSize" && pair.Key != "cursor") || pair.Value.Count != 1))
        {
            return Problem(HttpContext, Errors.Admin.SessionQuery);
        }

        var list = new ListAdminDeviceSessionsQuery(caller, query["pageSize"].FirstOrDefault(), query["cursor"].FirstOrDefault());
        var result = await bus.InvokeAsync<ErrorOr<AdminDeviceSessionPage>>(list, HttpContext.RequestAborted);
        return result.IsError ? Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPost("sessions/{sessionId:guid}/revoke")]
    [Authorize(Policy = ProviderSessions.DevicePolicy)]
    public async Task<IResult> RevokeAsync([FromRoute] Guid sessionId)
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !http.AcceptsMutation(HttpContext, origin))
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        if (Request.ContentLength > MaxRevokeBytes)
        {
            return LicensingProblems.Problem(HttpContext, 413, Errors.Admin.RequestTooLarge);
        }

        if (HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxRevokeBytes;
        }

        var request = await ReadReasonAsync(HttpContext);
        var command = new RevokeAdminDeviceSessionCommand(caller, sessionId, request?.Reason);
        var result = await bus.InvokeAsync<ErrorOr<Success>>(command, HttpContext.RequestAborted);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError);
        }

        if (caller.SessionId == sessionId)
        {
            AdminSignInHttp.ClearSession(HttpContext, origin);
        }

        return Results.NoContent();
    }

    [HttpPost("auth/sign-out")]
    [AllowAnonymous]
    public async Task<IResult> SignOutAsync()
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !tokens.IsConfigured)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SignInUnavailable);
        }

        if (!http.AcceptsMutation(HttpContext, origin))
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        var access = tokens.Read(AdminSignInHttp.ReadAccess(HttpContext, origin));
        var command = new SignOutAdminCommand(
            AdminSignInHttp.ReadRefresh(HttpContext, origin),
            access is null ? null : new(access.AdminId, access.SessionId, access.ExpiresAt));
        await bus.InvokeAsync(command, HttpContext.RequestAborted);
        AdminSignInHttp.ClearSession(HttpContext, origin);
        return Results.NoContent();
    }

    private static async Task<RevokeRequest?> ReadReasonAsync(HttpContext context)
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<RevokeRequest>(context.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Problem(HttpContext context, Error error) => LicensingProblems.Problem(
        context,
        error.Type switch
        {
            ErrorType.Unauthorized => 401,
            ErrorType.Forbidden => 403,
            ErrorType.NotFound => 404,
            _ => 400,
        },
        error.Code,
        error.Description);

    private sealed record RevokeRequest(string? Reason);
}
