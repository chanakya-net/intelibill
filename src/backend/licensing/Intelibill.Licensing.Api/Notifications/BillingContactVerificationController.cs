using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Infrastructure.Notifications;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Notifications;

/// <summary>
/// The standalone billing contact proof page and its confirmation. Anonymous: the emailed proof token is the
/// credential. The page answers only on its configured origin; a confirmation is budgeted, must come from that origin
/// and carries a small JSON body that this action reads itself.
/// </summary>
[AllowAnonymous]
[Route("billing-contact/verify")]
public sealed class BillingContactVerificationController(

    BillingContactVerificationPage page,
    IMessageBus bus,
    IContactProofBudget budget,
    TimeProvider clock) : ControllerBase
{
    private sealed record Submission(
        Guid AccountId,
        Guid ContactId,
        Guid OperationKey,
        string VerifiedEmail,
        string ProofToken,
        bool OptedIn,
        string? Locale);

    [HttpGet]
    public IResult Show([FromQuery] string? lang)
    {
        ProtectResponse();
        if (!page.Permits($"{Request.Scheme}://{Request.Host}"))
        {
            return Results.NotFound();
        }

        var (html, nonce) = BillingContactVerificationPage.Render(lang);
        Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; script-src 'nonce-{nonce}'; connect-src 'self'; base-uri 'none'; form-action 'none'; " +
            "frame-ancestors 'none'";
        return Results.Content(html, "text/html; charset=utf-8");
    }

    [HttpPost]
    public async Task<IResult> ConfirmAsync()
    {
        ProtectResponse();
        var ct = HttpContext.RequestAborted;
        var now = clock.GetUtcNow();
        if (await budget.TakeAsync(now, ct) is { } retryAt)
        {
            // The page renders every refusal itself, so a throttled confirmation keeps the empty body.
            BootstrapHttp.SetRetryAfter(HttpContext, retryAt, now);
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }
        if (!page.Permits($"{Request.Scheme}://{Request.Host}") || !page.Permits(Request.Headers.Origin.ToString()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!Request.HasJsonContentType() || Request.ContentLength is > 2048)
        {
            return Results.BadRequest();
        }

        var buffer = new byte[2049];
        var count = await Request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        if (count == buffer.Length)
        {
            return Results.BadRequest();
        }

        Submission? input;
        try
        {
            input = JsonSerializer.Deserialize<Submission>(buffer.AsSpan(0, count), JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        if (input is null || input.ProofToken is not { Length: > 0 and <= 256 })
        {
            return Results.BadRequest();
        }

        var consent = new ConfirmBillingContactConsentRequestV1(

            input.OperationKey,
            input.VerifiedEmail,
            input.ProofToken,
            input.OptedIn,
            input.Locale);
        var result = await bus.InvokeAsync<ErrorOr<BillingContactV1>>(

            new ConfirmBillingContactProofCommand(input.AccountId, input.ContactId, consent),
            ct);
        return result.IsError ? Results.BadRequest() : Results.NoContent();
    }

    private void ProtectResponse()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.XContentTypeOptions = "nosniff";
    }
}
