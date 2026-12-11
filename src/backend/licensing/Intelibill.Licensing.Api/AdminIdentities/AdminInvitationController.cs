using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Audit;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Administrator invitations: the platform owner's invitation page and invite (recent MFA and persisted ownership,
/// then the provider origin, request token and invitation budget), and the anonymous acceptance of an emailed one-use
/// invitation. Public signup does not exist.
/// </summary>
[Route("api/admin")]
public sealed partial class AdminInvitationController(
    IMessageBus bus,
    InvitationRequestGate gate,
    IAntiforgery antiforgery,
    IHostEnvironment environment,
    ILoggerFactory loggers) : ControllerBase
{
    private readonly ILogger inviteLogger = loggers.CreateLogger(AdminIdentityLogCategories.Invite);
    private readonly ILogger acceptLogger = loggers.CreateLogger(AdminIdentityLogCategories.Acceptance);

    private const string OwnerPath = "/api/admin/invitations";
    private const string AcceptancePath = "/api/admin/auth/invitation";
    private const int MaxRequestBytes = 4096;

    [HttpGet("invitations/context")]
    [Authorize(Policy = ProviderSessions.InvitationPolicy)]
    public async Task<IResult> ReadOwnerContextAsync()
    {
        var authority = await AuthorizeAsync();
        if (authority.IsError)
        {
            return Problem(HttpContext, authority.FirstError);
        }

        if (!BootstrapHttp.MatchesHost(HttpContext, authority.Value, environment))
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        return Results.Ok(new { requestToken = IssueRequestToken(authority.Value, OwnerPath) });
    }

    [HttpPost("invitations")]
    [Authorize(Policy = ProviderSessions.InvitationPolicy)]
    [AuditDenial(BootstrapAuditAction.InvitationManagementDenied)]
    public async Task<IResult> InviteAsync()
    {
        var authority = await AuthorizeAsync();
        if (authority.IsError)
        {
            return await RefuseAuthorityAsync(HttpContext, authority.FirstError);
        }

        var rejection = await CheckAsync(authority.Value, isAcceptance: false);
        if (rejection is not null)
        {
            if (rejection is IStatusCodeHttpResult { StatusCode: 403 or 429 } status)
            {
                await AuditRefusalAsync(HttpContext, status.StatusCode == 403 ? AuditReason.RequestRejected : AuditReason.RequestThrottled);
            }

            return rejection;
        }

        var request = await ReadAsync<InviteRequest>(HttpContext);
        var command = new InviteAdminCommand(ProviderSessions.ToActor(User)!, request?.Email);
        var result = await bus.InvokeAsync<ErrorOr<IssuedInvitation>>(command, HttpContext.RequestAborted);
        if (result.IsError)
        {
            return result.FirstError.Type == ErrorType.Forbidden
                ? await RefuseAuthorityAsync(
                    HttpContext,
                    result.FirstError)
                : Problem(HttpContext, result.FirstError, inviteLogger);
        }

        LogIssued(inviteLogger, result.Value.InvitationId);
        return Results.Json(
            new { invitationId = result.Value.InvitationId, expiresAt = result.Value.ExpiresAt },
            statusCode: StatusCodes.Status201Created);
    }

    [HttpGet("auth/invitation/context")]
    [AllowAnonymous]
    public async Task<IResult> ReadAcceptanceContextAsync()
    {
        var origin = await gate.ReadProviderOriginAsync(HttpContext);
        if (origin is null || !BootstrapHttp.MatchesHost(HttpContext, origin, environment))
        {
            return Results.Ok(new { available = false });
        }

        return Results.Ok(new { available = true, requestToken = IssueRequestToken(origin, AcceptancePath) });
    }

    [HttpPost("auth/invitation/accept")]
    [AllowAnonymous]
    public async Task<IResult> AcceptAsync()
    {
        var origin = await gate.ReadProviderOriginAsync(HttpContext);
        if (origin is null)
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        var rejection = await CheckAsync(origin, isAcceptance: true);
        if (rejection is not null)
        {
            return rejection;
        }

        var request = await ReadAsync<AcceptRequest>(HttpContext);
        var command = new AcceptAdminInvitationCommand(request?.InvitationToken, request?.Email, request?.Password);
        var result = await bus.InvokeAsync<ErrorOr<EnrollmentGrant>>(command, HttpContext.RequestAborted);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError, acceptLogger);
        }

        LogAccepted(acceptLogger);
        return BootstrapHttp.Enrollment(HttpContext, origin, result.Value);
    }

    private static async Task<IResult> RefuseAuthorityAsync(
        HttpContext context,
        Error error)
    {
        await AuditRefusalAsync(
            context,
            error.Code == Errors.Admin.InvitationRecentMfaRequired.Code
            ? AuditReason.RecentMfaRequired : AuditReason.CapabilityRequired);
        return Problem(context, error);
    }

    private static Task AuditRefusalAsync(HttpContext context, AuditReason reason) =>
        AdminAuditAccessDeniedHandler.RecordAsync(context, BootstrapAuditAction.InvitationManagementDenied, reason);

    private async Task<ErrorOr<string>> AuthorizeAsync()
    {
        var actor = ProviderSessions.ToActor(User);
        return actor is null
            ? Errors.Admin.InvitationAccessDenied
            : await bus.InvokeAsync<ErrorOr<string>>(new AuthorizeInvitationManagementQuery(actor), HttpContext.RequestAborted);
    }

    private async Task<IResult?> CheckAsync(
        string origin,
        bool isAcceptance)
    {
        var context = HttpContext;
        var rejection = await gate.CheckAsync(context, origin, isAcceptance);
        if (rejection is not null)
        {
            return rejection;
        }

        if (context.Request.ContentLength > MaxRequestBytes)
        {
            return LicensingProblems.Problem(context, 413, Errors.Admin.RequestTooLarge);
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxRequestBytes;
        }

        return null;
    }

    private string? IssueRequestToken(
        string origin,
        string path)
    {
        var tokens = antiforgery.GetTokens(HttpContext);
        if (tokens.CookieToken is { } cookie)
        {
            Response.Cookies.Append(BootstrapHttp.CsrfCookieName, cookie, BootstrapHttp.Cookie(origin, path));
        }

        return tokens.RequestToken;
    }

    private static IResult Problem(
        HttpContext context,
        Error error,
        ILogger logger)
    {
        LogRefused(logger, error.Code);
        return Problem(context, error);
    }

    private static IResult Problem(
        HttpContext context,
        Error error)
    {
        var status = error.Type switch
        {
            ErrorType.Conflict => 409,
            ErrorType.Unauthorized => 401,
            ErrorType.Forbidden => 403,
            ErrorType.Failure => 503,
            _ => 400,
        };
        return LicensingProblems.Problem(context, status, error.Code, error.Description);
    }

    private static async Task<T?> ReadAsync<T>(HttpContext context) where T : class
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Identifiers and outcome codes only: never the email, link, token or request body.
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Admin invitation {InvitationId} issued.")]
    private static partial void LogIssued(ILogger logger, Guid invitationId);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Admin invitation accepted; MFA enrollment pending.")]
    private static partial void LogAccepted(ILogger logger);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Admin invitation request refused ({Outcome}).")]
    private static partial void LogRefused(ILogger logger, string outcome);

    private sealed class InviteRequest
    {
        public string? Email { get; init; }
    }

    private sealed class AcceptRequest
    {
        public string? InvitationToken { get; init; }
        public string? Email { get; init; }
        public string? Password { get; init; }
    }
}
