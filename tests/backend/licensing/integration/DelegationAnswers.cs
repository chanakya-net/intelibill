using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Captures licensing's answer to a merchant-delegated call for a scenario golden. Instants come from run-dependent
/// clocks, change stamps, digests, member references, fixture e-mail addresses and fixture shop name suffixes are fresh
/// per run, so their presence and place are the contract, not their text. Shop lists come in shop identifier order, and
/// shop identifiers are fresh per run too, so a golden holds them in shop name order.
/// </summary>
internal static partial class DelegationAnswers
{
    internal static Task<JsonObject> CaptureAsync(HttpResponseMessage response) =>
        WireResponseSnapshot.CaptureAsync(response, Stabilize);

    /// <summary>The answer's exact headers and body text, with only identifiers and run-dependent values replaced.</summary>
    internal static async Task<JsonObject> ExactAsync(HttpResponseMessage response)
    {
        var snapshot = new WireResponseSnapshot();
        var text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
        var headers = new JsonObject();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers)
                     .Where(header => header.Key is not ("Date" or "Server" or "Transfer-Encoding"))
                     .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase))
        {
            headers[name.ToLowerInvariant()] = string.Join(", ", values);
        }

        return new JsonObject
        {
            ["status"] = (int)response.StatusCode,
            ["headers"] = headers,
            ["body"] = snapshot.Text(Instant().Replace(text, "{instant}")),
        };
    }

    /// <summary>A delegated path with its identifiers named, so the golden shows which route answered.</summary>
    internal static string Route(string path) => PathGuid().Replace(path, "{id}");

    private static void Stabilize(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            OrderShopsByName(array);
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

    private static void OrderShopsByName(JsonArray array)
    {
        if (array.Count < 2 || !array.All(item => item is JsonObject shop && shop.ContainsKey("shopId") && ShopName(shop) is not null))
        {
            return;
        }

        var ordered = array.OrderBy(item => ShopName((JsonObject)item!), StringComparer.Ordinal).ToArray();
        array.Clear();
        foreach (var item in ordered)
        {
            array.Add(item);
        }
    }

    private static string? ShopName(JsonObject shop) =>
        (shop["name"] ?? shop["shopName"]) is JsonValue value && value.TryGetValue<string>(out var name) ? name : null;

    private static string? Placeholder(string name, JsonNode? value)
    {
        if (value is not JsonValue text || !text.TryGetValue<string>(out var s))
        {
            return null;
        }

        if (WholeInstant().IsMatch(s))
        {
            return "{instant}";
        }

        if (name.EndsWith("Hash", StringComparison.Ordinal) || name.EndsWith("Digest", StringComparison.Ordinal)
            || name.EndsWith("Sha256", StringComparison.Ordinal))
        {
            return s.Length == 0 ? "" : "{digest}";
        }

        if (Stamp().IsMatch(s))
        {
            return "{stamp}";
        }

        if (Email().IsMatch(s))
        {
            return "{email}";
        }

        if (FixtureShopName().IsMatch(s))
        {
            return FixtureShopName().Replace(s, match => match.Groups["name"].Value + " {suffix}");
        }

        return Reference().IsMatch(s) ? Reference().Replace(s, match => match.Groups["kind"].Value + "-{reference}") : null;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex WholeInstant();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})")]
    private static partial Regex Instant();

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+$")]
    private static partial Regex Email();

    [GeneratedRegex("^(?<name>Status Trading) [0-9a-f]{8}$")]
    private static partial Regex FixtureShopName();

    [GeneratedRegex("(?<kind>[A-Z]{3})-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}")]
    private static partial Regex Reference();

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex PathGuid();
}
