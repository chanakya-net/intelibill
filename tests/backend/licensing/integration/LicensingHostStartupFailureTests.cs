using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A licensing host that cannot be built or started exits with code 1 and prints only the safe
/// <c>Licensing host failed (&lt;type&gt;).</c> line, never a configuration value. Recorded in
/// <c>wire-contracts/scenarios/LicensingHostStartupFailure.json</c>.
/// </summary>
public sealed partial class LicensingHostStartupFailureTests(LicensingHostStartupFailureTests.Goldens goldens)
    : IClassFixture<LicensingHostStartupFailureTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("LicensingHostStartupFailure");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    private const string Secret = "startup-failure-fixture-secret";

    public static TheoryData<string, Dictionary<string, string>> Failures => new()
    {
        { "no-database-configuration", new Dictionary<string, string>() },
        {
            "invalid-session-signing-key",
            WithDatabase(new Dictionary<string, string> { ["AdminSessions__SigningKey"] = Secret })
        },
        {
            "fixture-sessions-outside-development",
            WithDatabase(new Dictionary<string, string>
            {
                ["AdminFixtures__SessionDigest"] = new string('A', 64),
                ["AdminFixtures__AdminId"] = "0f0f0f0f-0000-4000-8000-000000000001",
            })
        },
    };

#pragma warning disable xUnit1045 // Preserve data provider shape and test discovery.
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_host_that_cannot_start_exits_one_with_only_the_safe_line(string caseName,
        Dictionary<string, string> settings)
#pragma warning restore xUnit1045
    {
        var environment = new Dictionary<string, string>(settings)
        {
            ["DOTNET_ENVIRONMENT"] = "Production",
            ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
        };

        var outcome = await LicensingApiProcess.RunAsync([], environment);

        Assert.Equal(1, outcome.ExitCode);
        Assert.Matches(SafeLine(), outcome.Errors);
        Assert.DoesNotContain(Secret, outcome.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, outcome.Errors, StringComparison.Ordinal);
        await goldens.Store.MatchAsync(caseName, new JsonObject
        {
            ["exitCode"] = outcome.ExitCode,
            ["stdout"] = LogEvents(outcome.Output),
            ["stderr"] = outcome.Errors,
        });
    }

    // Each structured log line, without its timestamp and stack frames (they move with the runtime version).
    private static JsonArray LogEvents(string output)
    {
        var events = new JsonArray();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parsed = JsonNode.Parse(line)!.AsObject();
            var kept = new JsonObject();
            foreach (var name in new[] { "@mt", "@l", "EventId", "SourceContext", "ExceptionTypes" })
            {
                kept[name] = parsed[name]?.DeepClone();
            }

            events.Add(kept);
        }

        return events;
    }

    private static Dictionary<string, string> WithDatabase(Dictionary<string, string> settings)
    {
        settings["LicensingDatabase__Host"] = "127.0.0.1";
        settings["LicensingDatabase__Port"] = "1";
        settings["LicensingDatabase__Database"] = "fixture";
        settings["LicensingDatabase__Username"] = "fixture";
        settings["LicensingDatabase__Password"] = Secret;
        return settings;
    }

    [GeneratedRegex(@"\ALicensing host failed \([A-Za-z0-9_`]+\)\.\r?\n\z")]
    private static partial Regex SafeLine();
}
