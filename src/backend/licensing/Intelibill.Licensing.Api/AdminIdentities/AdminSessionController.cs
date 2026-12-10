using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.AdminIdentities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// The signed-in administrator's own device sessions (list and revoke) and sign-out (anonymous: whatever the browser
/// still holds is ended, and both session cookies are cleared).
/// </summary>
[Route("api/admin")]
public sealed class AdminSessionController(AdminSignInHttp http, AdminAccessTokens tokens, AdminDeviceSessions sessions,
    AdminSignOutHandler signOut) : ControllerBase
{
    private const int MaxRevokeBytes = 1024;

    [HttpGet("sessions")]
    [Authorize(Policy = ProviderSessions.DevicePolicy)]
    public async Task<IResult> ListAsync()
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller) return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var query = Request.Query;
        if (query.Any(pair => (pair.Key != "pageSize" && pair.Key != "cursor") || pair.Value.Count != 1))
            return Problem(HttpContext, AdminDeviceSessions.InvalidQuery);
        var result = await sessions.ListAsync(caller, query["pageSize"].FirstOrDefault(),
            query["cursor"].FirstOrDefault(), HttpContext.RequestAborted);
        return result.IsError ? Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPost("sessions/{sessionId:guid}/revoke")]
    [Authorize(Policy = ProviderSessions.DevicePolicy)]
    public async Task<IResult> RevokeAsync([FromRoute] Guid sessionId)
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !http.AcceptsMutation(HttpContext, origin)) return InvitationRequestGate.Refused(HttpContext);
        if (ProviderSessions.ReadCaller(User) is not { } caller) return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        if (Request.ContentLength > MaxRevokeBytes)
            return BootstrapHttp.Problem(HttpContext, 413, "Admin.RequestTooLarge", "The request is too large.");
        if (HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = MaxRevokeBytes;
        var request = await ReadReasonAsync(HttpContext);
        var result = await sessions.RevokeAsync(caller, sessionId, request?.Reason, HttpContext.RequestAborted);
        if (result.IsError) return Problem(HttpContext, result.FirstError);
        if (caller.SessionId == sessionId) AdminSignInHttp.ClearSession(HttpContext, origin);
        return Results.NoContent();
    }

    [HttpPost("auth/sign-out")]
    [AllowAnonymous]
    public async Task<IResult> SignOutAsync()
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !tokens.IsConfigured)
            return BootstrapHttp.Problem(HttpContext, 503, "Admin.SignInUnavailable", "Provider sign-in is unavailable.");
        if (!http.AcceptsMutation(HttpContext, origin)) return InvitationRequestGate.Refused(HttpContext);
        var access = tokens.Read(AdminSignInHttp.ReadAccess(HttpContext, origin));
        await signOut.HandleAsync(AdminSignInHttp.ReadRefresh(HttpContext, origin),
            access is null ? null : new(access.AdminId, access.SessionId, access.ExpiresAt), HttpContext.RequestAborted);
        AdminSignInHttp.ClearSession(HttpContext, origin);
        return Results.NoContent();
    }

    private static async Task<RevokeRequest?> ReadReasonAsync(HttpContext context)
    {
        if (!context.Request.HasJsonContentType()) return null;
        try
        {
            return await context.Request.ReadFromJsonAsync<RevokeRequest>(context.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Problem(HttpContext context, Error error) => BootstrapHttp.Problem(context, error.Type switch
    {
        ErrorType.Unauthorized => 401,
        ErrorType.Forbidden => 403,
        ErrorType.NotFound => 404,
        _ => 400,
    }, error.Code, error.Description);

    private sealed record RevokeRequest(string? Reason);
}
