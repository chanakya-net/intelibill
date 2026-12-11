using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Captures a provider administration answer for a scenario golden. Instants come from run-dependent clocks, and
/// hashes and digests cover random identifiers, and fixture shop names carry a random suffix, so their presence and
/// place are the contract, not their text.
/// </summary>
internal static partial class AdministrationAnswers
{
    internal static Task<JsonObject> CaptureAsync(HttpResponseMessage response) =>
        WireResponseSnapshot.CaptureAsync(response, Stabilize);

    internal static async Task MatchAsync(ScenarioGoldens goldens, string caseName, HttpResponseMessage response) =>
        await goldens.MatchAsync(caseName, await CaptureAsync(response));

    private static void Stabilize(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                Stabilize(item);
            }

            return;
        }

        if (node is not JsonObject obj)
        {
            return;
        }

        foreach (var (name, value) in obj.ToArray())
        {
            if (Placeholder(name, value) is { } placeholder)
            {
                obj[name] = placeholder;
            }
            else
            {
                Stabilize(value);
            }
        }
    }

    private static string? Placeholder(string name, JsonNode? value)
    {
        if (value is not JsonValue text || !text.TryGetValue<string>(out var s))
        {
            return null;
        }

        if (Instant().IsMatch(s))
        {
            return "{instant}";
        }

        if (name.EndsWith("Hash", StringComparison.Ordinal) || name.EndsWith("Digest", StringComparison.Ordinal))
        {
            return s.Length == 0 ? "" : "{digest}";
        }

        if (FixtureShopName().IsMatch(s))
        {
            return FixtureShopName().Replace(s, match => match.Groups["name"].Value + " {suffix}");
        }

        return Reference().IsMatch(s) ? Reference().Replace(s, match => match.Groups["kind"].Value + "-{reference}") : null;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Instant();

    [GeneratedRegex("^(?<name>Status Trading) [0-9a-f]{8}$")]
    private static partial Regex FixtureShopName();

    [GeneratedRegex("(?<kind>ACC|ORD|PAY|MAN|RCT)-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}")]
    private static partial Regex Reference();
}
