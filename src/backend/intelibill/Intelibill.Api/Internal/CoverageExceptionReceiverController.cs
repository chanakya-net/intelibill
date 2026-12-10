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
/// Licensing's signed coverage replacement exception commands. Licensing calls them with a service proof, never a
/// merchant user, so no user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class CoverageExceptionReceiverController : ControllerBase
{
    [HttpPost(CoverageReplacementExceptionsV1.PreparePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> PrepareAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICoverageExceptionReceiver receiver) =>
        ReceiveAsync(transport, receiver, CoverageReplacementExceptionsV1.PrepareKind, CoverageReplacementExceptionsV1.PreparePath);

    [HttpPost(CoverageReplacementExceptionsV1.ConsumePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> ConsumeAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICoverageExceptionReceiver receiver) =>
        ReceiveAsync(transport, receiver, CoverageReplacementExceptionsV1.ConsumeKind, CoverageReplacementExceptionsV1.ConsumePath);

    [HttpPost(CoverageReplacementExceptionsV1.AbortPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> AbortAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICoverageExceptionReceiver receiver) =>
        ReceiveAsync(transport, receiver, CoverageReplacementExceptionsV1.AbortKind, CoverageReplacementExceptionsV1.AbortPath);

    private async Task<IResult> ReceiveAsync(
        MerchantEntitlementTransport transport,
        ICoverageExceptionReceiver receiver,
        string phase,
        string path)
    {
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, EntitlementSnapshotsV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var command = JsonSerializer.Deserialize<CoverageExceptionCommandV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (command?.IsValid(phase) != true)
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
