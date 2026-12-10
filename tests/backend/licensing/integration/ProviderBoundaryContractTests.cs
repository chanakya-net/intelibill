using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers of the provider console boundary, which answers before any route: a request that fails the console
/// authority check, and a route whose storage is unavailable. Recorded in
/// <c>wire-contracts/scenarios/ProviderBoundary.json</c>.
/// </summary>
public sealed class ProviderBoundaryContractTests(ProviderBoundaryContractTests.Goldens recorded)
    : IClassFixture<ProviderBoundaryContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens ProviderBoundary { get; } = new("ProviderBoundary");

        public async ValueTask DisposeAsync()
        {
            await ProviderBoundary.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_request_outside_the_console_authority_answers_as_recorded()
    {
        var goldens = recorded.ProviderBoundary;
        await using var api = DispatchHosts.Licensing(settings: new Dictionary<string, string?>
        {
            ["AdminConsole:PrivateOrigin"] = "https://admin-private.licensing.test",
            ["AdminConsole:PublicOrigin"] = "https://admin.licensing.test",
        });
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession);
        await goldens.MatchAsync("console authority refused", await client.SendAsync(request));
    }

    [Fact]
    public async Task Unavailable_provider_storage_answers_as_recorded()
    {
        var goldens = recorded.ProviderBoundary;
        var store = AccountStatusFailuresRunOnceTests.ThrowingStatusStore.Create(
            new NpgsqlException("fixture transient failure", new TimeoutException()));
        await using var api = DispatchHosts.Licensing(services => services.AddScoped(_ => store));
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession);
        await goldens.MatchAsync("storage unavailable", await client.SendAsync(request));
    }
}
