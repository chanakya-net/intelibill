using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Realtime;
using Microsoft.AspNetCore.Http.Connections;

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
    }
}
