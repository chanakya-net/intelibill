using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class FinanceAttentionTests
{
    /// <summary>The pinned v1 sample names every contract field and vocabulary so admin fixtures share one shape.</summary>
    [Fact]
    public void ContractSampleMatchesPinnedFields()
    {
        using var contract = OpenContract();
        AssertContractShape(contract.RootElement.GetProperty("sample"));
    }

    internal static void AssertContractShape(JsonElement response)
    {
        using var contract = OpenContract();
        var root = contract.RootElement;
        AssertNames(response, root, "responseFields");
        Assert.Equal(1, response.GetProperty("schemaVersion").GetInt32());
        AssertInSet(response.GetProperty("scope").GetString()!, root.GetProperty("scopes"));

        var policy = response.GetProperty("invoiceIssuancePolicy");
        AssertNames(policy, root, "policyFields");
        AssertInSet(policy.GetProperty("status").GetString()!, root.GetProperty("policyStatuses"));

        var counts = response.GetProperty("counts");
        AssertNames(counts, root, "countFields");

        var kinds = root.GetProperty("itemKinds");
        foreach (var item in response.GetProperty("items").EnumerateArray())
        {
            AssertNames(item, root, "itemFields");
            var kind = item.GetProperty("itemKind").GetString()!;
            Assert.True(kinds.TryGetProperty(kind, out var kindSpec), $"Unknown itemKind: {kind}");
            AssertInSet(item.GetProperty("status").GetString()!, kindSpec.GetProperty("statuses"));

            var action = item.GetProperty("action");
            AssertNames(action, root, "actionFields");
            Assert.Equal(kindSpec.GetProperty("actionKind").GetString(), action.GetProperty("kind").GetString());
        }
    }

    private static void AssertNames(JsonElement body, JsonElement root, string name)
    {
        var expected = root.GetProperty(name).EnumerateArray().Select(item => item.GetString()!).Order();
        Assert.Equal(expected, body.EnumerateObject().Select(field => field.Name).Order());
    }

    private static void AssertInSet(string actual, JsonElement allowed)
    {
        var set = allowed.EnumerateArray().Select(item => item.GetString()!).ToArray();
        Assert.Contains(actual, set);
    }

    private static JsonDocument OpenContract() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectPaths.Root,
            "tests/contracts/licensing/finance-attention-v1.json")));
}
