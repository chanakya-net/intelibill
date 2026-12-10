using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// A handler's scoped dependencies come from the scope Wolverine opens for the message, not the request's. Nothing
/// a controller resolves (a unit of work, a tenant session) is shared with the handler it dispatches to.
/// </summary>
public sealed class WolverineHandlerScopeTests
{
    [Fact]
    public async Task A_handler_gets_its_own_instance_of_a_scoped_service()
    {
        await using var host = await ProbeHosts.StartAsync(services: WolverineProbes.AddProbeMessaging);

        var ids = await host.GetTestClient().GetFromJsonAsync<ScopeIds>(
            new Uri("/probe/scope", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.NotNull(ids);
        Assert.NotEqual(Guid.Empty, ids.Controller);
        Assert.NotEqual(Guid.Empty, ids.Handler);
        Assert.NotEqual(ids.Controller, ids.Handler);
    }

    private sealed record ScopeIds(Guid Controller, Guid Handler);
}
