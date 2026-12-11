using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Licensing hosts for the Wolverine dispatch tests: no reachable database, and the claims-only provider session, so
/// a request reaches the route body without a store. A test replaces the store or the bus it observes.
/// </summary>
internal static class DispatchHosts
{
    internal static NpgsqlConnectionStringBuilder Unreachable() => new()
    {
        Host = "127.0.0.1",
        Port = 1,
        Database = "fixture",
        Username = "fixture",
        Password = "fixture",
    };

    internal static LicensingApiFactory Licensing(
        Action<IServiceCollection>? configure = null,
        IReadOnlyDictionary<string, string?>? settings = null) =>
        new(Unreachable(), configure: services =>
        {
            ClaimsOnlyProviderSession.Use(services);
            configure?.Invoke(services);
        }, settings: settings);

    /// <summary>What a licensing API process needs to build its host: an environment and the unreachable database.</summary>
    internal static Dictionary<string, string> ProcessEnvironment(string environment)
    {
        var settings = LicensingApiFactory.DatabaseSettings("LicensingDatabase", Unreachable())
            .ToDictionary(setting => setting.Key.Replace(":", "__", StringComparison.Ordinal), setting => setting.Value!);
        settings["DOTNET_ENVIRONMENT"] = environment;
        return settings;
    }

    internal static HttpRequestMessage ReadStatus(string session, string path = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(
            $"/api/admin/accounts/{Guid.NewGuid():D}/status{path}", UriKind.Relative));
        if (session.Length > 0)
        {
            request.Headers.Add(ClaimsOnlyProviderSession.Header, session);
        }

        return request;
    }

    /// <summary>The host's message handler chains, built when Wolverine started.</summary>
    internal static HandlerChain[] Chains(IServiceProvider services) => Graph(services).Chains;

    internal static HandlerGraph Graph(IServiceProvider services) =>
        ((WolverineRuntime)services.GetRequiredService<IWolverineRuntime>()).Handlers;
}
