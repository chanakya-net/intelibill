using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Licensing's answers to the merchant's delegated calls, observed on the bridge between the two hosts (a fixture started
/// with <c>observeDelegation</c>), and matched to a scenario golden one merchant action at a time.
/// </summary>
internal sealed class DelegatedCalls : IDisposable
{
    private readonly EntitlementDeliveryTransport _transport;
    private readonly Lock _gate = new();
    private readonly List<DelegatedCall> _calls = [];

    internal DelegatedCalls(EntitlementDeliveryTransport transport)
    {
        _transport = transport;
        transport.ResponseObserved += RecordAsync;
    }

    internal DelegatedCall[] Take()
    {
        lock (_gate)
        {
            var taken = _calls.ToArray();
            _calls.Clear();
            return taken;
        }
    }

    /// <summary>
    /// Runs one merchant action and matches licensing's answer to each delegated call it made. Signed deliveries can also
    /// arrive from the merchant's background workers at any time, so they count only for the step that drains them,
    /// and only once. <paramref name="scrub"/> replaces what an answer leaves fresh per run outside its JSON values.
    /// </summary>
    internal async Task<DelegatedStep> StepAsync(ScenarioGoldens goldens, string caseName,
        Func<Task<HttpResponseMessage>> call, bool delivery = false, Func<JsonObject, JsonObject>? scrub = null)
    {
        Take();
        using var response = await call();
        var text = await response.Content.ReadAsStringAsync();
        var observed = Take();
        var firstDelivery = delivery ? observed.FirstOrDefault(item => IsDelivery(item.Route)) : null;
        var calls = observed.Where(item => !IsDelivery(item.Route) || ReferenceEquals(item, firstDelivery)).ToArray();
        Assert.True(calls.Length > 0, $"{caseName}: no delegated call ({(int)response.StatusCode} {text})");
        for (var index = 0; index < calls.Length; index++)
        {
            var name = calls.Length == 1 ? caseName : $"{caseName} #{index + 1}";
            await goldens.MatchAsync(name, scrub is null ? calls[index].Answer : scrub(calls[index].Answer));
        }

        var json = response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;
        return new DelegatedStep(text.Length == 0 || !json ? default : JsonElement.Parse(text), calls);
    }

    public void Dispose() => _transport.ResponseObserved -= RecordAsync;

    private static bool IsDelivery(string route) =>
        route is "POST " + ShopTrialsV1.DeliveryPath or "POST " + ShopAffiliationsV1.DeliveryPath;

    private async Task RecordAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (!path.StartsWith(MerchantBillingDelegationV1.InternalPrefix + "/", StringComparison.Ordinal))
        {
            return;
        }

        await response.Content.LoadIntoBufferAsync(ct);
        var route = request.Method.Method + " " + DelegationAnswers.Route(path);
        var answer = await DelegationAnswers.CaptureAsync(response);
        answer["request"] = route;
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        var recorded = new RecordedDelegatedRequest(request.Method, request.RequestUri,
            [.. request.Headers.Select(header => (header.Key, header.Value.ToArray()))], body,
            request.Content?.Headers.ContentType?.ToString());
        var call = new DelegatedCall(route, answer, await DelegationAnswers.ExactAsync(response), recorded);
        lock (_gate)
        {
            _calls.Add(call);
        }
    }
}

/// <summary>A merchant action's answer body and the delegated calls it made.</summary>
internal sealed record DelegatedStep(JsonElement Body, DelegatedCall[] Calls);

/// <summary>One merchant-to-licensing delegated call: what licensing answered, and how to send the same request again.</summary>
internal sealed record DelegatedCall(string Route, JsonObject Answer, JsonObject ExactAnswer, RecordedDelegatedRequest Recorded)
{
    internal HttpRequestMessage Request() => Recorded.Build();
}

internal sealed record RecordedDelegatedRequest(HttpMethod Method, Uri Uri, (string Name, string[] Values)[] Headers,
    byte[]? Body, string? ContentType)
{
    internal HttpRequestMessage Build()
    {
        var request = new HttpRequestMessage(Method, Uri.PathAndQuery);
        foreach (var (name, values) in Headers)
        {
            request.Headers.TryAddWithoutValidation(name, values);
        }

        if (Body is not null)
        {
            request.Content = new ByteArrayContent(Body);
            if (ContentType is not null)
            {
                request.Content.Headers.TryAddWithoutValidation("Content-Type", ContentType);
            }
        }

        return request;
    }

    public override string ToString() => "[LOCAL FIXTURE CREDENTIAL]";
}
