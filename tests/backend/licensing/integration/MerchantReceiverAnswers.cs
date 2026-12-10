using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Shared.Security;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The merchant's successful answers to licensing's signed calls, observed on the bridge between the two hosts while
/// real licensing flows run. Each call is kept byte for byte, so a test can match its request and answer to a golden
/// and then send the merchant the same request again, the same body under a fresh proof, and the same body under an
/// expired proof. Identifiers, instants and digests are named; a digest of the request body is named for that body,
/// and every signature header (a proof or an assertion) is named, since the test keys are random per process.
/// </summary>
internal sealed partial class MerchantReceiverAnswers : IDisposable
{
    // Literal paths: these are the bytes on the wire, so a renamed constant must not move them.
    internal static readonly HashSet<string> Receivers = new(StringComparer.Ordinal)
    {
        "/internal/licensing/v1/capacity-reductions/consume",
        "/internal/licensing/v1/capacity-reductions/manifest",
        "/internal/licensing/v1/capacity-reductions/reserve",
        "/internal/licensing/v1/capacity-reservations/consume",
        "/internal/licensing/v1/capacity-reservations/reserve",
        "/internal/licensing/v1/coverage-replacement-exceptions/abort",
        "/internal/licensing/v1/coverage-replacement-exceptions/consume",
        "/internal/licensing/v1/coverage-replacement-exceptions/prepare",
        "/internal/licensing/v1/coverage-transfers/apply",
        "/internal/licensing/v1/coverage-transfers/check-shop-authority",
        "/internal/licensing/v1/entitlements",
        "/internal/merchant/v1/capacity-reductions/observe",
        "/internal/merchant/v1/closures/validate",
        "/internal/merchant/v1/licensing/notice-recipients",
    };

    // Rewrites a sorted request body with the characters the sender wrote unescaped (such as + in an offset).
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly EntitlementDeliveryTransport _transport;
    private readonly Lock _gate = new();
    private readonly List<SignedCall> _calls = [];

    internal MerchantReceiverAnswers(EntitlementDeliveryTransport transport)
    {
        _transport = transport;
        transport.ResponseObserved += RecordAsync;
    }

    /// <summary>
    /// Matches the first successful call to <paramref name="path"/> (or the first whose request body satisfies
    /// <paramref name="which"/>), then the merchant's answers to that request sent again, to its body under a fresh
    /// proof, and to its body under a proof that expired a day before the original was issued.
    /// </summary>
    internal async Task MatchAsync(ScenarioGoldens goldens, HttpClient merchant, string path, Func<byte[], bool>? which = null)
    {
        SignedCall? call;
        lock (_gate)
            call = _calls.FirstOrDefault(item => item.Path == path && (which is null || which(item.Request.Body ?? [])));
        Assert.True(call is not null, $"{path}: no successful signed call was observed.");
        await goldens.MatchAsync($"{path} success", call.Answer);

        var body = call.Request.Body ?? [];
        using var again = call.Request.Build();
        await MatchResentAsync(goldens, merchant, $"{path} same request again", again, body);
        var issuedAt = IssuedAt(call.Request);
        using var fresh = await _transport.SignedAsync(body, new BillingDelegationClock { Now = issuedAt }, path: path);
        await MatchResentAsync(goldens, merchant, $"{path} same body with a fresh proof", fresh, body);
        using var expired = await _transport.SignedAsync(body, new BillingDelegationClock { Now = issuedAt.AddDays(-1) }, path: path);
        await MatchResentAsync(goldens, merchant, $"{path} same body with an expired proof", expired, body);
    }

    public void Dispose() => _transport.ResponseObserved -= RecordAsync;

    private static async Task MatchResentAsync(ScenarioGoldens goldens, HttpClient merchant, string name,
        HttpRequestMessage request, byte[] requestBody)
    {
        using var response = await merchant.SendAsync(request);
        await goldens.MatchAsync(name, await ExactAsync(response, requestBody));
    }

    private async Task RecordAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (!Receivers.Contains(path) || !response.IsSuccessStatusCode)
            return;
        await response.Content.LoadIntoBufferAsync(ct);
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        var recorded = new RecordedDelegatedRequest(request.Method, request.RequestUri,
            [.. request.Headers.Select(header => (header.Key, header.Value.ToArray()))], body,
            request.Content?.Headers.ContentType?.ToString());
        var answer = await ExactAsync(response, body ?? []);
        answer["request"] = new JsonObject
        {
            ["method"] = request.Method.Method,
            ["path"] = path,
            ["contentType"] = request.Content?.Headers.ContentType?.ToString(),
            ["body"] = Normalized(Ordered(Encoding.UTF8.GetString(body ?? [])), body ?? []),
        };
        lock (_gate)
            _calls.Add(new SignedCall(path, answer, recorded));
    }

    private static async Task<JsonObject> ExactAsync(HttpResponseMessage response, byte[] requestBody)
    {
        var text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
        var headers = new JsonObject();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers)
                     .Where(header => header.Key is not ("Date" or "Server"))
                     .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase))
        {
            headers[name.ToLowerInvariant()] = IsSignature(name) ? "{signature}" : string.Join(", ", values);
        }

        return new JsonObject
        {
            ["status"] = (int)response.StatusCode,
            ["headers"] = headers,
            ["body"] = Normalized(TraceId().Replace(text, "\"traceId\":\"{traceId}\""), requestBody),
        };
    }

    // The merchant signs each answer body; the header is named for its purpose (a proof or an assertion).
    private static bool IsSignature(string header) =>
        header.EndsWith("-Proof", StringComparison.OrdinalIgnoreCase)
        || header.EndsWith("-Assertion", StringComparison.OrdinalIgnoreCase);

    // Fixture users and shops carry random names; identifiers stay numbered, so the answer still links to its request.
    private static string Normalized(string text, byte[] requestBody)
    {
        var requestDigest = SignedServiceAssertion.Digest(requestBody);
        text = Digest().Replace(text, match =>
            match.Value.Equals(requestDigest, StringComparison.OrdinalIgnoreCase) ? "{sha256:request}" : "{sha256:other}");
        text = ShopName().Replace(Email().Replace(Instant().Replace(text, "{instant}"), "{email}"), "Status Trading {name}");
        return new WireResponseSnapshot().Text(text);
    }

    /// <summary>
    /// Licensing lists a request's shops in an order PostgreSQL decides, so each list of objects in a request body is
    /// sorted by its text with identifiers and digests left out. Answers are kept in the merchant's own order.
    /// </summary>
    private static string Ordered(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return json;
        }

        if (node is null)
            return json;
        Sort(node);
        return node.ToJsonString(Unescaped);
    }

    private static void Sort(JsonNode node)
    {
        if (node is JsonObject item)
        {
            foreach (var (_, child) in item.ToArray())
            {
                if (child is not null)
                    Sort(child);
            }

            return;
        }

        if (node is not JsonArray list)
            return;
        foreach (var child in list.OfType<JsonNode>())
            Sort(child);
        if (!list.All(child => child is JsonObject))
            return;
        var sorted = list.Select(child => child!.DeepClone())
            .OrderBy(child => Digest().Replace(Guid().Replace(child.ToJsonString(), "{guid}"), "{sha256}"), StringComparer.Ordinal)
            .ToArray();
        list.Clear();
        foreach (var child in sorted)
            list.Add(child);
    }

    // The original proof's issue time: a resent body is signed in the same time frame, so only the proof differs.
    private static DateTimeOffset IssuedAt(RecordedDelegatedRequest request)
    {
        var authorization = request.Headers.Single(header => header.Name == "Authorization").Values.Single();
        var payload = authorization["Bearer ".Length..].Split('.')[1];
        using var claims = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(payload));
        return DateTimeOffset.FromUnixTimeSeconds(claims.RootElement.GetProperty("iat").GetInt64());
    }

    private sealed record SignedCall(string Path, JsonObject Answer, RecordedDelegatedRequest Request);

    [GeneratedRegex("(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])")]
    private static partial Regex Digest();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})")]
    private static partial Regex Instant();

    [GeneratedRegex("\"traceId\":\"[^\"]*\"")]
    private static partial Regex TraceId();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]+")]
    private static partial Regex Email();

    [GeneratedRegex("Status Trading [0-9a-f]{8}")]
    private static partial Regex ShopName();

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex Guid();
}
