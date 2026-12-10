using System.Text.Json;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Api.Realtime;
using Intelibill.Licensing.Application.Registrations;
using Microsoft.AspNetCore.Http.Connections;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Licensing.Infrastructure.Registrations;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Http;
using Npgsql;

namespace Intelibill.Licensing.Api.Entitlements;

internal static class ShopRegistrationEndpoints
{
    internal static void MapShopRegistrations(this WebApplication app)
    {
        app.MapHub<RegisteredShopHub>("/api/admin/live/registered-shops", options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.CloseOnAuthenticationExpiration = true;
        }).RequireAuthorization(ProviderSessions.StatusPolicy)
            .RequireAuthorization(policy => policy.RequireClaim(ProviderSessions.CapabilityClaim, "shop-registrations.read"));
        app.MapPost(ShopRegistrationV1.Path, ReceiveAsync).AllowAnonymous();
        app.MapPost("/api/admin/lookups/registered-shops", SearchAsync).RequireAuthorization(ProviderSessions.StatusPolicy)
            .RequireAuthorization(policy => policy.RequireClaim(ProviderSessions.CapabilityClaim, "shop-registrations.read"));
    }

    private static async Task<IResult> ReceiveAsync(HttpContext context, LicensingEntitlementTransport transport,
        ShopRegistrationInbox inbox)
    {
        const string path = ShopRegistrationV1.Path;
        if (await PrivateIntegrationRequest.ReadAsync(context, path, 8192) is not { } request
            || transport.VerifyRegistration(request.Token, request.Body) is not { } proof)
            return Results.Unauthorized();
        try
        {
            var shop = JsonSerializer.Deserialize<ShopRegistrationV1>(request.Body, EntitlementSnapshotsV1.Json);
            if (shop?.IsValid() != true) return Results.BadRequest();
            var receipt = await inbox.ReceiveAsync(shop, proof.Digest, context.RequestAborted);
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

    private static async Task<IResult> SearchAsync(HttpContext context, AdminSignInHttp http, RegisteredShopLookup directory)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await CatalogueDraftEndpoints.AcceptAsync(context, http) is { } refused) return refused;
        if (AdminManualPaymentEndpoints.Caller(context) is not { } caller) return AdminManualPaymentEndpoints.SessionEnded(context);
        var body = await CatalogueDraftEndpoints.ReadAsync<RegisteredShopRequest>(context, 4096);
        if (body.Refusal is not null) return body.Refusal;
        return AdminManualPaymentEndpoints.Respond(context, await directory.ReadAsync(caller, body.Value, context.RequestAborted));
    }
}
