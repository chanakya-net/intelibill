using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Turns an HTTP answer into a stable JSON record of what a caller observes: status, the headers that carry
/// contract (media type, caching, cookies with every attribute, redirects, downloads, security headers) and
/// the body. Identifiers, trace IDs and per-run secrets are replaced with numbered placeholders, so the
/// record changes only when the answer does. Casing, nulls, enum spelling and property order are kept.
/// </summary>
internal sealed partial class WireResponseSnapshot
{
    // Headers that vary by transport or run, not by contract.
    private static readonly HashSet<string> IgnoredHeaders =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "Date", "Server", "Transfer-Encoding", "Content-Length", "traceparent", "tracestate", "Request-Context",
    ];

    // Values that are fresh per run (CSRF proofs, setup secrets, tokens). Their presence and shape is the contract.
    private static readonly HashSet<string> SecretProperties =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "requestToken", "setupSecret", "otpauthUri", "token", "accessToken", "refreshToken", "proof", "csrf",
        "recoveryCode", "recoveryCodes", "invitationToken",
    ];

    private readonly Dictionary<string, string> _guids = [with(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Applied to a JSON body before normalisation, to remove what a route itself leaves unordered or volatile.</summary>
    internal Action<JsonNode>? Stabilize { get; init; }

    internal static async Task<JsonObject> CaptureAsync(HttpResponseMessage response, Action<JsonNode>? stabilize = null)
    {
        var body = await response.Content.ReadAsByteArrayAsync();
        return new WireResponseSnapshot { Stabilize = stabilize }.Capture(response, body);
    }

    internal JsonObject Capture(HttpResponseMessage response, byte[] body)
    {
        var headers = new JsonObject();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers)
                     .Where(header => !IgnoredHeaders.Contains(header.Key))
                     .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase))
        {
            var normalized = values.Select(value => NormalizeHeader(name, value)).ToArray();
            headers[name.ToLowerInvariant()] = normalized.Length == 1
                ? JsonValue.Create(normalized[0])
                : new JsonArray(normalized.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        }

        var snapshot = new JsonObject
        {
            ["status"] = (int)response.StatusCode,
            ["headers"] = headers,
            ["body"] = CaptureBody(response.Content.Headers.ContentType?.MediaType, body),
        };
        if (IsCompactJson(response.Content.Headers.ContentType?.MediaType, body) is { } compact)
        {
            snapshot["compactJson"] = compact;
        }

        return snapshot;
    }

    // The body is compared re-serialised, which hides escaping and whitespace; this records whether the wire text was
    // exactly the serializer's compact default form, so a changed encoder or indentation still shows.
    private static bool? IsCompactJson(string? mediaType, byte[] body)
    {
        if (body.Length == 0 || mediaType is null || !mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(body)?.ToJsonString() == Encoding.UTF8.GetString(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal string Text(string value) => GuidPattern().Replace(value, match => Placeholder(match.Value));

    private JsonNode? CaptureBody(string? mediaType, byte[] body)
    {
        if (body.Length == 0)
        {
            return null;
        }

        if (mediaType is not null && mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var parsed = JsonNode.Parse(body);
                if (parsed is not null)
                {
                    Stabilize?.Invoke(parsed);
                }

                return Normalize(parsed, propertyName: null);
            }
            catch (JsonException)
            {
                return new JsonObject { ["unparsedJson"] = Text(Encoding.UTF8.GetString(body)) };
            }
        }

        if (mediaType is not null && mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            return new JsonObject { ["text"] = Text(Encoding.UTF8.GetString(body)) };
        }

        return new JsonObject
        {
            ["bytes"] = body.Length,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(body)),
        };
    }

    private JsonNode? Normalize(JsonNode? node, string? propertyName)
    {
        switch (node)
        {
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (name, value) in obj)
                {
                    copy[name] = Normalize(value, name);
                }

                return copy;
            case JsonArray array:
                return new JsonArray(array.Select(item => Normalize(item, propertyName)).ToArray());
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                return JsonValue.Create(NormalizeString(propertyName, value.GetValue<string>()));
            default:
                return node?.DeepClone();
        }
    }

    private string NormalizeString(string? propertyName, string value)
    {
        if (propertyName is not null && propertyName.Equals("traceId", StringComparison.OrdinalIgnoreCase))
        {
            return "{traceId}";
        }

        if (propertyName is not null && SecretProperties.Contains(propertyName) && value.Length > 0)
        {
            return "{secret}";
        }

        return Text(value);
    }

    private string NormalizeHeader(string name, string value)
    {
        if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
        {
            return NormalizeCookie(value);
        }

        if (name.EndsWith("-Proof", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("-Signature", StringComparison.OrdinalIgnoreCase))
        {
            return value.Length == 0 ? "" : "{signature}";
        }

        return Text(value);
    }

    // The cookie value is a per-run credential; its name and every attribute are the contract.
    private string NormalizeCookie(string value)
    {
        var parts = value.Split(';', 2);
        var pair = parts[0].Split('=', 2);
        var cookieValue = pair.Length == 2 && pair[1].Length > 0 ? "{value}" : "";
        var attributes = parts.Length == 2 ? ";" + parts[1] : "";
        return pair[0] + "=" + cookieValue + Text(attributes);
    }

    private string Placeholder(string guid)
    {
        if (!_guids.TryGetValue(guid, out var placeholder))
        {
            placeholder = "{guid" + (_guids.Count + 1).ToString(CultureInfo.InvariantCulture) + "}";
            _guids[guid] = placeholder;
        }

        return placeholder;
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();
}
