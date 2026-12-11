using System.Text.Json;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Billing;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Internal;

/// <summary>
/// Licensing's signed question about an account closure's shops; the validation is signed back. Licensing calls it with a
/// service proof, never a merchant user, so no user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class ShopClosureValidationController(
    MerchantEntitlementTransport transport,
    IMerchantClosureValidationReceiver consents) : ControllerBase
{
    [HttpPost(ShopClosuresV1.ValidationPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> ValidateAsync()
    {
        var path = ShopClosuresV1.ValidationPath;
        var ct = HttpContext.RequestAborted;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, ShopClosuresV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var input = JsonSerializer.Deserialize<ClosureValidationV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (input is null)
            {
                return Results.BadRequest();
            }

            var validated = await consents.ValidateAsync(input, proof, ct);
            if (validated.IsError)
            {
                // Licensing reads this 409 by status, problem+json and code. Should IProblemDetailsService ever be
                // registered, MVC's writer would claim this controller and send an empty body, so keep it unregistered
                // or write this answer without it.
                return validated.FirstError.Code == ShopClosuresV1.ReviewChangedCode
                    ? Results.Problem(statusCode: 409, extensions: new Dictionary<string, object?>
                    { ["code"] = ShopClosuresV1.ReviewChangedCode })
                    : Results.StatusCode(503);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(validated.Value, EntitlementSnapshotsV1.Json);
            var signature = await transport.SignClosureValidationAsync(bytes, ct);
            if (signature is null)
            {
                return Results.StatusCode(503);
            }

            HttpContext.Response.Headers.CacheControl = "no-store";
            HttpContext.Response.Headers[ShopClosuresV1.ProofHeader] = signature;
            return Results.Bytes(bytes, "application/json");
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
    }
}
