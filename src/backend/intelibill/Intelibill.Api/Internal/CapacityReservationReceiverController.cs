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
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Api.Internal;

/// <summary>
/// Licensing's signed capacity reservation commands for a paid capacity increase. Licensing calls them with a service
/// proof, never a merchant user, so no user budget, suspension or read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class CapacityReservationReceiverController : ControllerBase
{
    [HttpPost(CapacityReservationV1.ReservePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> ReserveAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICapacityReservationReceiver receiver) =>
        ReceiveAsync(transport, receiver, CapacityReservationV1.Reserve, CapacityReservationV1.ReservePath);

    [HttpPost(CapacityReservationV1.ConsumePath)]
    [LicenceAction(LicenceAction.InternalService)]
    public Task<IResult> ConsumeAsync(
        [FromServices] MerchantEntitlementTransport transport,
        [FromServices] ICapacityReservationReceiver receiver) =>
        ReceiveAsync(transport, receiver, CapacityReservationV1.Consume, CapacityReservationV1.ConsumePath);

    private async Task<IResult> ReceiveAsync(
        MerchantEntitlementTransport transport,
        ICapacityReservationReceiver receiver,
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
            var command = JsonSerializer.Deserialize<CapacityReservationV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (command?.IsValid(phase) != true)
                return Results.BadRequest();
            var result = await receiver.ReceiveAsync(command, request.Body, proof, HttpContext.RequestAborted);
            return !result.IsError ? Results.NoContent() : result.FirstError.Type switch
            {
                ErrorType.Unauthorized => Results.Unauthorized(),
                ErrorType.Conflict when result.FirstError.Code != LicenceErrors.BusyCode => Results.Conflict(),
                _ => Results.StatusCode(503),
            };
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
