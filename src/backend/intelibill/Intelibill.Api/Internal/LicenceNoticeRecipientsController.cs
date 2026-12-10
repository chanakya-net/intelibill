using ErrorOr;
using System.Text.Json;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Billing;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Intelibill.Api.Internal;

/// <summary>
/// Licensing's signed question about who may receive a licence notice for an account; the answer is signed back.
/// Licensing calls it with a service proof, never a merchant user, so no user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class LicenceNoticeRecipientsController : ControllerBase
{
    [HttpPost(LicenseNoticesV1.RecipientAuthorityPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> InspectAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] INoticeRecipientAuthorityReceiver receiver)
    {
        const string path = LicenseNoticesV1.RecipientAuthorityPath;
        var ct = HttpContext.RequestAborted;
        const int limit = LicenseNoticesV1.RecipientAuthorityMaxRequestBytes;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, limit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var input = JsonSerializer.Deserialize<NoticeRecipientAuthorityRequestV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (input?.IsValid() != true)
                return Results.BadRequest();

            var answer = await receiver.InspectAsync(input, proof, ct);
            if (answer.IsError)
            {
                return answer.FirstError.Type switch
                {
                    ErrorType.Validation => Results.BadRequest(),
                    ErrorType.Unauthorized => Results.Unauthorized(),
                    _ => Results.StatusCode(503),
                };
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(answer.Value, EntitlementSnapshotsV1.Json);
            if (bytes.Length > LicenseNoticesV1.RecipientAuthorityMaxResponseBytes
                || await transport.SignNoticeRecipientAuthorityAsync(bytes, ct) is not { } signature)
            {
                return Results.StatusCode(503);
            }

            HttpContext.Response.Headers.CacheControl = "no-store";
            HttpContext.Response.Headers[LicenseNoticesV1.ProofHeader] = signature;
            return Results.Bytes(bytes, "application/json");
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        catch (NpgsqlException)
        {
            return Results.StatusCode(503);
        }
    }
}
