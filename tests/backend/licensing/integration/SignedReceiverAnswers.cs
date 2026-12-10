using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Shared.Security;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Licensing's successful answers to the merchant's signed calls (merchant events, shop registrations and the shop
/// affiliation decision delivery), observed on the bridge between the two hosts while real merchant flows run. Each
/// answer is kept byte for byte with its exact request, so a test can match it to a golden and then send the same
/// request again. Only identifiers, instants and digests are named: a digest of the request body it answers is named
/// for that body, so a receipt stays pinned to the bytes it acknowledges.
/// </summary>
internal sealed partial class SignedReceiverAnswers : IDisposable
{
    // Literal paths: these are the bytes on the wire, so a renamed constant must not move them.
    internal static readonly HashSet<string> Receivers = new(StringComparer.Ordinal)
    {
        "/internal/licensing/v1/customer/affiliation-decisions",
        "/internal/licensing/v1/merchant-events/acknowledgement",
        "/internal/licensing/v1/merchant-events/capacity-reduction",
        "/internal/licensing/v1/merchant-events/capacity-reservation",
        "/internal/licensing/v1/merchant-events/coverage-replacement-consent",
        "/internal/licensing/v1/merchant-events/coverage-replacement-exception-consent",
        "/internal/licensing/v1/merchant-events/coverage-replacement-exception-receipt",
        "/internal/licensing/v1/merchant-events/coverage-slot-consent",
        "/internal/licensing/v1/merchant-events/coverage-transfer-consent",
        "/internal/licensing/v1/merchant-events/coverage-transfer-receipt",
        "/internal/licensing/v1/merchant-events/device-observation",
        "/internal/licensing/v1/merchant-events/reconciliation",
        "/internal/licensing/v1/shop-registrations",
    };

    private readonly EntitlementDeliveryTransport _transport;
    private readonly Lock _gate = new();
    private readonly List<SignedCall> _calls = [];

    internal SignedReceiverAnswers(EntitlementDeliveryTransport transport)
    {
        _transport = transport;
        transport.ResponseObserved += RecordAsync;
    }

    /// <summary>
    /// Matches the first successful call to <paramref name="path"/> (or the first whose request body satisfies
    /// <paramref name="which"/>), then the answer to the same request sent again, directly to licensing.
    /// </summary>
    internal async Task MatchAsync(ScenarioGoldens goldens, HttpClient licensing, string path, Func<byte[], bool>? which = null)
    {
        SignedCall? call;
        lock (_gate)
            call = _calls.FirstOrDefault(item => item.Path == path && (which is null || which(item.Request.Body ?? [])));
        Assert.True(call is not null, $"{path}: no successful signed call was observed.");
        await goldens.MatchAsync($"{path} success", call.Answer);
        using var again = call.Request.Build();
        using var response = await licensing.SendAsync(again);
        await goldens.MatchAsync($"{path} same request again", await ExactAsync(response, call.Request.Body ?? []));
    }

    public void Dispose() => _transport.ResponseObserved -= RecordAsync;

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
        };
        lock (_gate)
            _calls.Add(new SignedCall(path, answer, recorded));
    }

    private static async Task<JsonObject> ExactAsync(HttpResponseMessage response, byte[] requestBody)
    {
        var snapshot = new WireResponseSnapshot();
        var requestDigest = SignedServiceAssertion.Digest(requestBody);
        var text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
        text = Digest().Replace(text, match =>
            match.Value.Equals(requestDigest, StringComparison.OrdinalIgnoreCase) ? "{sha256:request}" : "{sha256:other}");
        var headers = new JsonObject();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers)
                     .Where(header => header.Key is not ("Date" or "Server"))
                     .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase))
            headers[name.ToLowerInvariant()] = string.Join(", ", values);
        return new JsonObject
        {
            ["status"] = (int)response.StatusCode,
            ["headers"] = headers,
            ["body"] = snapshot.Text(TraceId().Replace(Instant().Replace(text, "{instant}"), "\"traceId\":\"{traceId}\"")),
        };
    }

    private sealed record SignedCall(string Path, JsonObject Answer, RecordedDelegatedRequest Request);

    [GeneratedRegex("(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])")]
    private static partial Regex Digest();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})")]
    private static partial Regex Instant();

    [GeneratedRegex("\"traceId\":\"[^\"]*\"")]
    private static partial Regex TraceId();
}
