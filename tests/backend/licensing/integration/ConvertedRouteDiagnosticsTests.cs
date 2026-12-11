using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Serilog.Core;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// An accepted, deliberate difference of converted routes: MVC route templates have no leading <c>/</c>, so the
/// <c>Route</c> the safe diagnostic writer logs and the <c>http.route</c> of the request span (both the endpoint's
/// <c>RoutePattern.RawText</c>) lose it, as merchant controller routes already do. Minimal API routes keep it.
/// </summary>
public sealed class ConvertedRouteDiagnosticsTests
{
    private const string Converted = "api/admin/accounts/{account:guid}/status";
    private const string ConvertedAdministration = "api/admin/accounts/{account:guid}/notifications";
    private const string MinimalApi = "/health/live";

    [Fact]
    public async Task A_converted_route_is_named_without_a_leading_slash_in_its_route_pattern()
    {
        await using var api = DispatchHosts.Licensing();

        var patterns = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains(Converted, patterns);
        Assert.Contains(ConvertedAdministration, patterns);
        Assert.Contains(MinimalApi, patterns);
        Assert.DoesNotContain("/" + Converted, patterns);
        Assert.DoesNotContain("/" + ConvertedAdministration, patterns);
    }

    [Fact]
    public async Task The_safe_diagnostic_log_of_a_converted_route_names_it_without_a_leading_slash()
    {
        var logs = new AdminInvitationTests.CapturedLogs();
        var store = AccountStatusFailuresRunOnceTests.ThrowingStatusStore.Create(
            new NpgsqlException("fixture transient failure", new TimeoutException()));
        await using var api = DispatchHosts.Licensing(services =>
        {
            services.AddSingleton<ILogEventSink>(logs);
            services.AddScoped(_ => store);
        });
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession);
        using var response = await client.SendAsync(request);

        await logs.WaitForAsync("Bootstrap.StorageUnavailable");
        var unexpected = Assert.Single(logs.Events, entry => entry.Contains("Bootstrap.StorageUnavailable", StringComparison.Ordinal));
        Assert.Contains($"Route=\"{Converted}\"", unexpected, StringComparison.Ordinal);
    }
}
