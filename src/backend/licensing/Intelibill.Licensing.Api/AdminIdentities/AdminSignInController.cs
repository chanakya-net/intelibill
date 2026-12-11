using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Provider sign-in (anonymous: the exact provider origin and CSRF proof, a bounded JSON body, then the account's
/// sign-in budget before any credential check) and the signed-in session's own view.
/// </summary>
[Route("api/admin/auth")]
public sealed class AdminSignInController(
    AdminSignInHttp http,
    AdminAccessTokens tokens,
    IMessageBus bus,
    IAdminSignInBudget budget,
    TimeProvider clock) : ControllerBase
{
    private const int MaxRequestBytes = 4096;

    [HttpGet("sign-in/context")]
    [AllowAnonymous]
    public async Task<IResult> ReadContextAsync()
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !tokens.IsConfigured)
        {
            return SignInUnavailable(HttpContext);
        }

        return Results.Ok(new { requestToken = http.IssueCsrf(HttpContext, origin) });
    }

    [HttpPost("sign-in")]
    [AllowAnonymous]
    public async Task<IResult> SignInAsync()
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !tokens.IsConfigured)
        {
            return SignInUnavailable(HttpContext);
        }

        if (!http.AcceptsMutation(HttpContext, origin))
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        if (Request.ContentLength > MaxRequestBytes)
        {
            return LicensingProblems.Problem(HttpContext, 413, Errors.Admin.RequestTooLarge);
        }

        if (HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxRequestBytes;
        }

        var request = await ReadRequestAsync(HttpContext);
        var subject = BootstrapValidation.NormalizeEmail(request?.Email) ?? "";
        var now = clock.GetUtcNow();
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));
        if (await budget.TakeAsync(digest, now, HttpContext.RequestAborted) is { } retryAt)
        {
            return BootstrapHttp.Throttled(HttpContext, retryAt, now, Errors.Admin.Throttled);
        }

        var command = new SignInAdminCommand(request?.Email, request?.Password, request?.Otp);
        var result = await bus.InvokeAsync<ErrorOr<AdminSessionGrant>>(command, HttpContext.RequestAborted);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError, clock.GetUtcNow());
        }

        var grant = result.Value;
        AdminSignInHttp.WriteSession(HttpContext, origin, tokens.Create(grant.Session, grant.AccessIssuedAt), grant);
        return Results.Ok(new { accessExpiresAt = grant.AccessIssuedAt + AdminSession.AccessLifetime });
    }

    [HttpGet("session")]
    [Authorize(Policy = BootstrapAuthorization.BusinessPolicy)]
    public IResult ReadSession()
    {
        var identity = User.Identities.FirstOrDefault(item => item.AuthenticationType == ProviderSessions.Scheme);
        if (identity is null)
        {
            return Results.Unauthorized();
        }

        return Results.Ok(new
        {
            capabilities = identity.FindAll(ProviderSessions.CapabilityClaim).Select(claim => claim.Value)
                .Distinct(StringComparer.Ordinal),
            adminId = identity.FindFirst(ClaimTypes.NameIdentifier)?.Value,
            sessionId = identity.FindFirst(ProviderSessions.SessionIdClaim)?.Value,
            accessExpiresAt = identity.FindFirst(ProviderSessions.AccessExpiresClaim)?.Value,
        });
    }

    private static async Task<SignInRequest?> ReadRequestAsync(HttpContext context)
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<SignInRequest>(context.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult SignInUnavailable(HttpContext context) =>
        LicensingProblems.Problem(context, Errors.Admin.SignInUnavailable);

    private static IResult Problem(
        HttpContext context,
        Error error,
        DateTimeOffset now)
    {
        if (error.Metadata?.TryGetValue("retryAt", out var retryAt) == true && retryAt is DateTimeOffset instant)
        {
            return BootstrapHttp.Throttled(context, instant, now, Errors.Admin.Throttled);
        }

        return LicensingProblems.Problem(context, error.Type == ErrorType.Failure ? 503 : 401, error.Code, error.Description);
    }

    private sealed class SignInRequest
    {
        public string? Email { get; init; }
        public string? Password { get; init; }
        public string? Otp { get; init; }
    }
}
