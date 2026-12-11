using System.Text.Json.Nodes;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class ScenarioGoldenCoverageTests
{
    [Fact]
    public async Task Disposal_refuses_a_recorded_case_that_was_not_replayed()
    {
        Assert.SkipWhen(WireContractFiles.Updating, "Coverage assertions exercise replay mode, not recording.");
        var expected = new JsonObject { ["covered"] = new JsonObject(), ["missed"] = new JsonObject() };
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var goldens = new ScenarioGoldens("coverage-probe", expected: expected);
#pragma warning restore CA2000
        await goldens.MatchAsync("covered", []);

        var error = await Record.ExceptionAsync(async () => await goldens.DisposeAsync());

        Assert.NotNull(error);
        Assert.Contains("missed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disposal_accepts_all_recorded_cases_replayed_exactly_once()
    {
        Assert.SkipWhen(WireContractFiles.Updating, "Coverage assertions exercise replay mode, not recording.");
        var expected = new JsonObject { ["covered"] = new JsonObject() };
        var goldens = new ScenarioGoldens("coverage-probe", expected: expected);

        await goldens.MatchAsync("covered", []);

        await goldens.DisposeAsync();
    }
}
