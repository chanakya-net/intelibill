using Intelibill.Tests.Integration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Integration.Tests;

/// <summary>
/// The merchant host suppresses detailed handler failure logs and exception span events that can quote request data.
/// Inline failures reach the safe error path; queued handlers may still emit redacted error-queue summaries.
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
