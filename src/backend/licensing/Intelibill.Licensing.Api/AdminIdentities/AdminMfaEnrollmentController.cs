using System.Security.Claims;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Authenticator enrollment for an administrator holding an MFA-pending enrollment credential: the request token, the
/// setup secret and the verified first code, each behind the prepared origin and request token.
/// </summary>
[Route("api/admin/auth/bootstrap/enrollment/mfa")]
[Authorize(Policy = BootstrapAuthorization.EnrollmentScheme)]
public sealed class AdminMfaEnrollmentController(
    MfaEnrollmentGate gate,
    IAntiforgery antiforgery,
    IBootstrapSecrets secrets,
    IMessageBus bus,
    TimeProvider clock) : ControllerBase
{
    private const int MaxVerifyBytes = 1024;

    [HttpGet("")]
    public async Task<IResult> ReadContextAsync()
    {
        var adminOrigin = await gate.ReadAdminOriginAsync(HttpContext);
        var tokens = antiforgery.GetTokens(HttpContext);
        if (tokens.CookieToken is { } cookie)
        {
            Response.Cookies.Append(BootstrapHttp.CsrfCookieName, cookie, BootstrapHttp.Cookie(adminOrigin!, BootstrapHttp.Path));
        }

        return Results.Ok(new { requestToken = tokens.RequestToken });
    }

    [HttpPost("start")]
    public async Task<IResult> StartAsync()
    {
        if (!await gate.IsValidRequestAsync(HttpContext))
        {
            return MfaEnrollmentGate.Rejected(HttpContext);
        }

        var (admin, digest) = Enrollment();
        var command = new StartMfaEnrollmentCommand(admin, digest);
        var result = await bus.InvokeAsync<ErrorOr<AdminMfaSetup>>(command, HttpContext.RequestAborted);
        return result.IsError ? Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPost("verify")]
    public async Task<IResult> VerifyAsync()
    {
        if (!await gate.IsValidRequestAsync(HttpContext))
        {
            return MfaEnrollmentGate.Rejected(HttpContext);
        }

        if (Request.ContentLength > MaxVerifyBytes)
        {
            return LicensingProblems.Problem(HttpContext, 413, Errors.Mfa.RequestTooLarge);
        }

        if (HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxVerifyBytes;
        }

        var otp = await ReadOtpAsync(HttpContext);
        var (admin, digest) = Enrollment();
        // Once the body and request context are accepted, persist the attempt even if the browser disconnects.
        var command = new CompleteMfaEnrollmentCommand(admin, digest, otp);
        var result = await bus.InvokeAsync<ErrorOr<AdminMfaCompletion>>(command, CancellationToken.None);
        if (result.IsError)
        {
            var error = result.FirstError;
            if (error.NumericType == 429 && error.Metadata?["retryAt"] is DateTimeOffset retryAt)
            {
                return BootstrapHttp.Throttled(HttpContext, retryAt, clock.GetUtcNow(), error);
            }

            return Problem(HttpContext, error);
        }

        var origin = Request.Headers.Origin.ToString();
        Response.Cookies.Delete(BootstrapHttp.CookieName, BootstrapHttp.Cookie(origin, "/api/admin"));
        return Results.Ok(new { state = "enrollmentComplete", recoveryCodes = result.Value.RecoveryCodes });
    }

    private static async Task<string?> ReadOtpAsync(HttpContext context)
    {
        try
        {
            return context.Request.HasJsonContentType()
                ? (await context.Request.ReadFromJsonAsync<ProofRequest>(context.RequestAborted))?.Otp
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private (Guid AdminId, string Digest) Enrollment() =>
        (Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            secrets.HashEnrollment(Request.Cookies[BootstrapHttp.CookieName]!));

    private static IResult Problem(HttpContext context, Error error) =>
        LicensingProblems.Problem(
            context,
            error.Type switch
            {
                ErrorType.Unauthorized => 401,
                ErrorType.Failure => 503,
                _ => 400,
            },
            error.Code,
            error.Description);

    private sealed class ProofRequest
    {
        public string? Otp { get; init; }
    }
}
