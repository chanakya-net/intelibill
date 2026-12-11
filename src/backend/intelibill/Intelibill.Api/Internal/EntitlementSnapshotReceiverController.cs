using ErrorOr;
using System.Text.Json;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Api.Internal;

/// <summary>
/// Licensing's signed entitlement snapshots, applied to the shop's licence projection and acknowledged with the bytes
/// licensing records. Licensing calls it with a service proof, never a merchant user, so no user budget, suspension or
/// read audit applies.
/// </summary>
[AllowAnonymous]
[DisableRateLimit]
public sealed class EntitlementSnapshotReceiverController(
    MerchantEntitlementTransport transport,
    EntitlementProjectionStore projection,
    LicenceAuthorityNotifications notifications) : ControllerBase
{
    [HttpPost(EntitlementSnapshotsV1.SnapshotPath)]
    [LicenceAction(LicenceAction.InternalService)]
    public async Task<IResult> ApplyAsync()
    {
        const string path = EntitlementSnapshotsV1.SnapshotPath;
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, path, EntitlementSnapshotsV1.BodyLimit) is not { } request
            || transport.Verify(request.Token, request.Body) is not { } proof)
        {
            return Results.Unauthorized();
        }

        try
        {
            var snapshot = JsonSerializer.Deserialize<EntitlementSnapshotV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (snapshot is null || !snapshot.HasValidIdentity())
            {
                return Results.BadRequest();
            }

            var result = await projection.ApplyWithChangeAsync(snapshot, request.Body, proof, HttpContext.RequestAborted);
            if (!result.IsError)
            {
                if (result.Value.Changed)
                {
                    notifications.Schedule(snapshot.ShopId);
                }

                return Results.Bytes(result.Value.Acknowledgement, "application/json");
            }

            if (result.FirstError.Code is CoverageReplacementsV1.AwaitingRelease or CoverageReplacementExceptionsV1.AwaitingRelease)
            {
                return Results.StatusCode(StatusCodes.Status423Locked);
            }

            if (result.FirstError.Code == LicenceErrors.BusyCode)
            {
                return Results.StatusCode(503);
            }

            return result.FirstError.Type == ErrorType.Conflict ? Results.Conflict() : Results.Unauthorized();
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException
            or DbUpdateException { InnerException: NpgsqlException })
        {
            return Results.StatusCode(503);
        }
    }
}
