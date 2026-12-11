using System.Text.Json;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Intelibill.Api.Internal;

/// <summary>
/// Licensing's signed command to apply an approved coverage transfer. Licensing calls it with a service proof, never a
/// merchant user, so no user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class CoverageTransferReceiverController(
    MerchantEntitlementTransport transport,
    ICoverageTransferReceiver receiver) : ControllerBase
{
    [HttpPost(CoverageTransferApprovalsV1.CommandPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> ApplyAsync()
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
            {
                return Results.BadRequest();
            }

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
