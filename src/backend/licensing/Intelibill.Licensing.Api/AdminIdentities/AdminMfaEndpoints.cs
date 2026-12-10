using System.Security.Claims;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;

namespace Intelibill.Licensing.Api.AdminIdentities;

internal static class AdminMfaEndpoints
{
    internal static void MapAdminMfa(this WebApplication app)
    {
        var group = app.MapGroup(BootstrapHttp.Path + "/enrollment/mfa")
            .RequireAuthorization(BootstrapAuthorization.EnrollmentScheme);
        group.MapGet("", ContextAsync);
        group.MapPost("/start", StartAsync);
        group.MapPost("/verify", VerifyAsync);
    }

    private static async Task<IResult> ContextAsync(HttpContext context, MfaEnrollmentGate gate, IAntiforgery antiforgery)
    {
        var adminOrigin = await gate.ReadAdminOriginAsync(context);
        var tokens = antiforgery.GetTokens(context);
        if (tokens.CookieToken is { } cookie)
            context.Response.Cookies.Append(BootstrapHttp.CsrfCookieName, cookie,
                BootstrapHttp.Cookie(adminOrigin!, BootstrapHttp.Path));
        return Results.Ok(new { requestToken = tokens.RequestToken });
    }

    private static async Task<IResult> StartAsync(HttpContext context, MfaEnrollmentGate gate, IBootstrapSecrets secrets,
        IAdminMfaEnrollment enrollment)
    {
        if (!await gate.IsValidRequestAsync(context)) return MfaEnrollmentGate.Rejected(context);
        var (admin, digest) = Enrollment(context, secrets);
        var result = await enrollment.StartAsync(admin, digest, context.RequestAborted);
        return result.IsError ? Problem(context, result.FirstError) : Results.Ok(result.Value);
    }

    private static async Task<IResult> VerifyAsync(HttpContext context, MfaEnrollmentGate gate, IBootstrapSecrets secrets,
        IAdminMfaEnrollment enrollment, TimeProvider clock)
    {
        if (!await gate.IsValidRequestAsync(context)) return MfaEnrollmentGate.Rejected(context);
        const int maxBytes = 1024;
        if (context.Request.ContentLength > maxBytes)
            return BootstrapHttp.Problem(context, 413, "Mfa.RequestTooLarge", "The verification request is too large.");
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = maxBytes;
        var otp = await ReadOtpAsync(context);
        var (admin, digest) = Enrollment(context, secrets);
        // Once the body and request context are accepted, persist the attempt even if the browser disconnects.
        var result = await enrollment.CompleteAsync(admin, digest, otp, CancellationToken.None);
        if (result.IsError)
        {
            var error = result.FirstError;
            if (error.NumericType == 429 && error.Metadata?["retryAt"] is DateTimeOffset retryAt)
                return BootstrapHttp.Throttled(context, retryAt, clock.GetUtcNow(), error.Code);
            return Problem(context, error);
        }

        var origin = context.Request.Headers.Origin.ToString();
        context.Response.Cookies.Delete(BootstrapHttp.CookieName, BootstrapHttp.Cookie(origin, "/api/admin"));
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

    private static (Guid AdminId, string Digest) Enrollment(HttpContext context, IBootstrapSecrets secrets) =>
        (Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            secrets.HashEnrollment(context.Request.Cookies[BootstrapHttp.CookieName]!));

    private static IResult Problem(HttpContext context, Error error) =>
        BootstrapHttp.Problem(context, error.Type switch
        {
            ErrorType.Unauthorized => 401,
            ErrorType.Failure => 503,
            _ => 400,
        }, error.Code, error.Description);

    private sealed class ProofRequest
    {
        public string? Otp { get; init; }
    }
}
