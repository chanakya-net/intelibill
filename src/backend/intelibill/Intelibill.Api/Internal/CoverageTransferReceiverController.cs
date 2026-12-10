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
/// Licensing's signed coverage transfer calls. Licensing calls them with a service proof, never a merchant user, so no
/// user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class CoverageTransferReceiverController : ControllerBase
{
    /// <summary>Licensing's signed review-time question about one named shop; the answer is signed back.</summary>
    [HttpPost(CoverageTransfersV1.ShopAuthorityPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> CheckShopAuthorityAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICoverageTransferAuthorityReceiver receiver)
    {
        const string path = CoverageTransfersV1.ShopAuthorityPath;
        var ct = HttpContext.RequestAborted;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, CoverageTransfersV1.MaxRequestBytes) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var input = JsonSerializer.Deserialize<CoverageTransferShopAuthorityCheckV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (input?.IsValid() != true)
                return Results.BadRequest();
            var answer = await receiver.CheckAsync(input, proof, ct);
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
            if (await transport.SignCoverageTransferAuthorityAsync(bytes, ct) is not { } signature)
                return Results.StatusCode(503);
            HttpContext.Response.Headers.CacheControl = "no-store";
            HttpContext.Response.Headers[CoverageTransfersV1.ProofHeader] = signature;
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

    /// <summary>Licensing's signed command to apply an approved coverage transfer.</summary>
    [HttpPost(CoverageTransferApprovalsV1.CommandPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> ApplyAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICoverageTransferReceiver receiver)
    {
        const string path = CoverageTransferApprovalsV1.CommandPath;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, EntitlementSnapshotsV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var command = JsonSerializer.Deserialize<TransferCommandV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (command?.IsValid() != true)
                return Results.BadRequest();
            return SignedWriteAnswers.From(
                await receiver.ReceiveAsync(command, request.Body, proof, HttpContext.RequestAborted));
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
