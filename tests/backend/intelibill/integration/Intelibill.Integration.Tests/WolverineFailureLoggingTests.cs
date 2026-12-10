using Intelibill.Tests.Integration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Integration.Tests;

/// <summary>
/// The merchant host writes no failure log and no exception span event of Wolverine's own for any handler it serves:
/// a message prints every member, and an exception's text can quote request data. The failure itself still reaches
/// the safe error path.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class WolverineFailureLoggingTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task Merchant_dispatch_writes_no_failure_log_and_no_exception_event_of_its_own()
    {
        using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        var options = factory.Services.GetRequiredService<IWolverineRuntime>().Options;
        var chains = factory.Services.GetRequiredService<HandlerGraph>().AllChains().ToArray();

        Assert.False(options.Tracking.RecordExceptionsOnSpans);
        Assert.NotEmpty(chains);
        Assert.All(chains, chain => Assert.Equal(LogLevel.None, chain.FailureLogLevel));
    }
}
