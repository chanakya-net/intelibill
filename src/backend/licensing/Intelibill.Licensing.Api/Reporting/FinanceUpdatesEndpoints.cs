using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Realtime;
using Microsoft.AspNetCore.Http.Connections;

namespace Intelibill.Licensing.Api.Reporting;

/// <summary>The provider finance updates hub: Billing administrators on a real provider session, over WebSockets only.</summary>
internal static class FinanceUpdatesEndpoints
{
    internal static void MapFinanceUpdates(this WebApplication app)
    {
        app.MapHub<FinanceUpdatesHub>("/api/admin/live/finance", options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.CloseOnAuthenticationExpiration = true;
        }).RequireAuthorization(ProviderSessions.StatusPolicy)
            .RequireAuthorization(policy => policy.RequireClaim(ProviderSessions.CapabilityClaim, "billing"));
    }
}
