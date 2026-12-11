using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Tests.Integration;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Checked-in golden answers under <c>wire-contracts/</c>. A test compares each recorded answer with the one the
/// host gives now; <c>UPDATE_WIRE_CONTRACTS=1</c> rewrites the files instead, to be reviewed as a diff.
/// </summary>
internal static class WireContractFiles
{
    internal const string UpdateVariable = "UPDATE_WIRE_CONTRACTS";
    internal const string Folder = "tests/backend/licensing/integration/wire-contracts";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static bool Updating => RouteInventoryRows.UpdateRequested(UpdateVariable);

    internal static string PathOf(string relative) => Path.Combine(ProjectPaths.Root, Folder, relative);

    internal static string Render(JsonNode? node) => node?.ToJsonString(Indented) ?? "null";

    internal static async Task<JsonObject> ReadAsync(string relative)
    {
        var path = PathOf(relative);
        Assert.True(File.Exists(path), $"Missing golden file {relative}. Run with {UpdateVariable}=1 to record it.");
        return JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
    }

    internal static async Task WriteAsync(string relative, JsonObject content)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, Render(content) + "\n");
    }

    internal static IEnumerable<string> List(string relativeFolder)
    {
        var folder = PathOf(relativeFolder);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal)
                .Select(file => Path.GetRelativePath(PathOf(""), file))
            : [];
    }

    /// <summary>Describes a mismatch, or returns null when the answer matches the record.</summary>
    internal static string? Difference(string caseName, JsonNode? expected, JsonNode? actual)
    {
        var expectedText = Render(expected);
        var actualText = Render(actual);
        return expectedText == actualText
            ? null
            : $"{caseName}\n--- recorded\n{expectedText}\n+++ actual\n{actualText}";
    }
}

/// <summary>
/// Named golden answers for one scenario class, kept in <c>wire-contracts/&lt;folder&gt;/&lt;name&gt;.json</c>. Each
/// test records its answers in order; the file is written once, when the class finishes in update mode.
/// </summary>
internal sealed class ScenarioGoldens(string name, string folder = "scenarios", JsonObject? expected = null) : IAsyncDisposable
{
    private readonly string _relative = Path.Combine(folder, name + ".json");
    private readonly SortedDictionary<string, JsonNode?> _recorded = [with(StringComparer.Ordinal)];
    private JsonObject? _expected = expected;
    private readonly HashSet<string> _matched = [with(StringComparer.Ordinal)];

    internal async Task MatchAsync(string caseName, HttpResponseMessage response) =>
        await MatchAsync(caseName, await WireResponseSnapshot.CaptureAsync(response));

    /// <summary>Matches an answer together with what the test observed beside it (for example rows charged).</summary>
    internal async Task MatchAsync(string caseName, HttpResponseMessage response, JsonObject observed)
    {
        var actual = await WireResponseSnapshot.CaptureAsync(response);
        actual["observed"] = observed;
        await MatchAsync(caseName, actual);
    }

    internal async Task MatchAsync(string caseName, JsonObject actual)
    {
        if (WireContractFiles.Updating)
        {
            Assert.True(_recorded.TryAdd(caseName, actual), $"Case {caseName} recorded twice.");
            return;
        }

        _expected ??= await WireContractFiles.ReadAsync(_relative);
        Assert.True(_expected.TryGetPropertyValue(caseName, out var expected),
            $"No recorded answer for {caseName}. Run with {WireContractFiles.UpdateVariable}=1 to record it.");
        var difference = WireContractFiles.Difference(caseName, expected, actual);
        Assert.True(difference is null, difference);
        Assert.True(_matched.Add(caseName), $"Case {caseName} matched twice.");
    }

    public async ValueTask DisposeAsync()
    {
        if (!WireContractFiles.Updating)
        {
            _expected ??= await WireContractFiles.ReadAsync(_relative);
            var missed = _expected.Select(pair => pair.Key).Except(_matched, StringComparer.Ordinal).Order(StringComparer.Ordinal);
            Assert.Empty(missed);
            return;
        }

        Assert.NotEmpty(_recorded);
        var content = new JsonObject();
        foreach (var (key, value) in _recorded)
        {
            content[key] = value;
        }

        await WireContractFiles.WriteAsync(_relative, content);
    }
}
