using System.Text.Json.Nodes;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CapabilityDelegationTests
{
    /// <summary>
    /// Golden answer of a Platform Owner's successful capability change, headers and body. Recorded in
    /// <c>wire-contracts/scenarios/AdminCapabilities.json</c>; the refusals are in the bad-input and gate-order files.
    /// </summary>
    [Fact]
    public async Task Capability_change_answers_the_platform_owner_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("AdminCapabilities");
        await using var fixture = await StartAsync();
        using var owner = await fixture.SignInOwnerAsync();
        await fixture.EnrollOperatorAsync(owner);
        var target = await FindAsync(owner, OperatorEmail);

        using var saved = await UpdateAsync(owner, target, ["support", "billing"]);

        await goldens.MatchAsync("changed", await WireResponseSnapshot.CaptureAsync(saved, StabilizeVersion));
    }

    /// <summary>The row version comes from a database counter shared by the class's tests; that it is a number is the contract.</summary>
    private static void StabilizeVersion(JsonNode body)
    {
        if (body["version"] is JsonValue version && version.TryGetValue<long>(out _))
        {
            body["version"] = "{number}";
        }
    }
}
