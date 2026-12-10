using ErrorOr;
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
/// Licensing's signed capacity reduction calls. Licensing calls them with a service proof, never a merchant user, so no
/// user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class CapacityReductionReceiverController : ControllerBase
{
    /// <summary>Licensing's signed question about the shops a reduction would keep; the observation is signed back.</summary>
    [HttpPost(ReductionTransportV1.ObservePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> ObserveAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] IReductionReservationReceiver receiver)
    {
        var path = ReductionTransportV1.ObservePath;
        var ct = HttpContext.RequestAborted;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, ReductionTransportV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var input = JsonSerializer.Deserialize<ReductionObservationRequestV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (input?.IsValid() != true)
                return Results.BadRequest();
            var result = await receiver.ObserveAsync(input, proof, ct);
            if (result.IsError)
                return result.FirstError.Type == ErrorType.Unauthorized ? Results.Unauthorized() : Results.StatusCode(503);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(result.Value, EntitlementSnapshotsV1.Json);
            if (bytes.Length > ReductionTransportV1.BodyLimit
                || await transport.SignReductionObservationAsync(bytes, ct) is not { } signature)
            {
                return Results.StatusCode(503);
            }

            HttpContext.Response.Headers.CacheControl = "no-store";
            HttpContext.Response.Headers[ReductionTransportV1.ProofHeader] = signature;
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

    [HttpPost(ReductionTransportV1.ManifestPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> ReceiveManifestAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] IReductionReservationReceiver receiver)
    {
        var path = ReductionTransportV1.ManifestPath;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, ReductionTransportV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var page = JsonSerializer.Deserialize<ReductionManifestPageV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (page?.IsValid() != true)
                return Results.BadRequest();
            return SignedWriteAnswers.From(
                await receiver.ReceiveManifestAsync(page, request.Body, proof, HttpContext.RequestAborted));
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

    [HttpPost(ReductionTransportV1.ReservePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> ReserveAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] IReductionReservationReceiver receiver) =>
        ReceiveReservationAsync(transport, receiver, ReductionTransportV1.ReserveKind, ReductionTransportV1.ReservePath);

    [HttpPost(ReductionTransportV1.ConsumePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> ConsumeAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] IReductionReservationReceiver receiver) =>
        ReceiveReservationAsync(transport, receiver, ReductionTransportV1.ConsumeKind, ReductionTransportV1.ConsumePath);

    private async Task<IResult> ReceiveReservationAsync(
        MerchantEntitlementTransport transport,
        IReductionReservationReceiver receiver,
        string phase,
        string path)
    {
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, ReductionTransportV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body, path) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var command = JsonSerializer.Deserialize<ReductionReservationV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (command?.IsValid(phase) != true)
                return Results.BadRequest();
            return SignedWriteAnswers.From(
                await receiver.ReceiveReservationAsync(command, request.Body, proof, HttpContext.RequestAborted));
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
