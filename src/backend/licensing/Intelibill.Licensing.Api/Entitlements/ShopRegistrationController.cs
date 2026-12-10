using System.Text.Json;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Licensing.Infrastructure.Registrations;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Intelibill.Licensing.Api.Entitlements;

/// <summary>
/// The merchant's signed shop registration delivery. Anonymous to the authorization pipeline: the bounded raw body is read
/// and its registration assertion verified before the shop is decoded, so an unsigned call is refused with a bare 401.
/// </summary>
[AllowAnonymous]
[Route(ShopRegistrationV1.Path)]
public sealed class ShopRegistrationController(LicensingEntitlementTransport transport, ShopRegistrationInbox inbox)
    : ControllerBase
{
    private const int BodyLimit = 8192;

    [HttpPost]
    public async Task<IResult> ReceiveAsync()
    {
        if (await PrivateIntegrationRequest.ReadAsync(HttpContext, ShopRegistrationV1.Path, BodyLimit) is not { } request
            || transport.VerifyRegistration(request.Token, request.Body) is not { } proof)
            return Results.Unauthorized();
        try
        {
            var shop = JsonSerializer.Deserialize<ShopRegistrationV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (shop?.IsValid() != true)
                return Results.BadRequest();
            var receipt = await inbox.ReceiveAsync(shop, proof.Digest, HttpContext.RequestAborted);
            return receipt is null ? Results.Conflict() : Results.Json(receipt);
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            return Results.StatusCode(503);
        }
    }
}
