using System.Globalization;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Bootstrap;

/// <summary>
/// First-owner setup (anonymous): the setup page context, proof consumption and enrollment resumption, each behind the
/// setup origin, request token and setup budget before any proof is read; and the pending enrollment's own view.
/// </summary>
[Route("api/admin/auth/bootstrap")]
public sealed class BootstrapController(
    IMessageBus bus,
    BootstrapRequestGate gate,
    IAntiforgery antiforgery,
    IHostEnvironment environment) : ControllerBase
{
    private const int MaxRequestBytes = 4096;

    [HttpGet("context")]
    [AllowAnonymous]
    public async Task<IResult> ReadContextAsync()
    {
        var query = new ReadBootstrapContextQuery(Request.Host.Value, BootstrapHttp.AllowsLoopbackHttp(environment));
        var view = await bus.InvokeAsync<BootstrapContextView>(query, HttpContext.RequestAborted);
        if (!view.HostMatches)
        {
            return Results.Ok(new { available = false, canResume = false });
        }

        var (_, available, canResume, adminOrigin) = view;
        var tokens = available || canResume ? antiforgery.GetTokens(HttpContext) : null;
        if (tokens?.CookieToken is { } cookie)
        {
            Response.Cookies.Append(BootstrapHttp.CsrfCookieName, cookie, BootstrapHttp.Cookie(adminOrigin!, BootstrapHttp.Path));
        }

        return Results.Ok(new { available, canResume, requestToken = tokens?.RequestToken });
    }

    [HttpPost("")]
    [AllowAnonymous]
    public Task<IResult> ConsumeAsync() =>
        CompleteAsync(
            isResume: false,
            async origin =>
        {
            var request = await ReadAsync<ProofRequest>(HttpContext);
            var command = new ConsumeBootstrapProofCommand(request?.ProofToken, request?.Password, origin);
            return await bus.InvokeAsync<ErrorOr<EnrollmentGrant>>(command, HttpContext.RequestAborted);
        });

    [HttpPost("enrollment/resume")]
    [AllowAnonymous]
    public Task<IResult> ResumeAsync() =>
        CompleteAsync(
            isResume: true,
            async origin =>
        {
            var request = await ReadAsync<ResumeRequest>(HttpContext);
            var command = new ResumeBootstrapEnrollmentCommand(request?.Email, request?.Password, origin);
            return await bus.InvokeAsync<ErrorOr<EnrollmentGrant>>(command, HttpContext.RequestAborted);
        });

    [HttpGet("enrollment")]
    [Authorize(Policy = BootstrapAuthorization.EnrollmentScheme)]
    public IResult ReadEnrollment()
    {
        var expires = User.FindFirst(BootstrapAuthorization.ExpiryClaim)!.Value;
        return BootstrapHttp.EnrollmentResponse(DateTimeOffset.Parse(expires, CultureInfo.InvariantCulture));
    }

    private async Task<IResult> CompleteAsync(
        bool isResume,
        Func<string, Task<ErrorOr<EnrollmentGrant>>> submit)
    {
        var origin = Request.Headers.Origin.ToString();
        var rejection = await gate.CheckAsync(HttpContext, origin, isResume);
        if (rejection is not null)
        {
            return rejection;
        }

        if (Request.ContentLength > MaxRequestBytes)
        {
            return LicensingProblems.Problem(HttpContext, 413, Errors.Bootstrap.RequestTooLarge);
        }

        if (HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxRequestBytes;
        }

        var result = await submit(origin);
        if (result.IsError)
        {
            var error = result.FirstError;
            var status = error.Type switch
            {
                ErrorType.Conflict => 409,
                ErrorType.Unauthorized => 401,
                _ => 400,
            };
            return LicensingProblems.Problem(HttpContext, status, error.Code, error.Description);
        }

        return BootstrapHttp.Enrollment(HttpContext, origin, result.Value);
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

    private sealed class ProofRequest
    {
        public string? ProofToken { get; init; }
        public string? Password { get; init; }
    }

    private sealed class ResumeRequest
    {
        public string? Email { get; init; }
        public string? Password { get; init; }
    }
}
