using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Security;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Records a real entitlement delivery in both directions: licensing's signed snapshot to the merchant, the
/// merchant's signed acknowledgement answer, and the merchant's acknowledgement event back to licensing. Bodies
/// and headers are kept byte for byte except identifiers (numbered placeholders, shared across the exchange)
/// and SHA-256 digests, which are named after the captured bytes they hash, so the acknowledgement digest is
/// pinned to the snapshot it acknowledges. Recorded in <c>wire-contracts/signed/delivery-exchange.json</c>.
/// </summary>
public sealed partial class SignedDeliveryExchangeTests(LicensingPostgreSqlFixture database, SignedDeliveryExchangeTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<SignedDeliveryExchangeTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("delivery-exchange", "signed");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    private sealed record Exchange(string Path, byte[] RequestBody, string[] RequestHeaders, int Status,
        IReadOnlyList<KeyValuePair<string, string>> ResponseHeaders, byte[] ResponseBody);

    [Fact]
    public async Task Snapshot_delivery_and_acknowledgement_keep_their_recorded_bytes_and_digests()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database);
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner);
        using var observation = Capture(fixture);
        var exchanges = observation.Exchanges;

        await fixture.DrainAsync(source: true);
        await fixture.DrainAsync(source: false);

        Assert.NotEmpty(exchanges);
        await goldens.Store.MatchAsync("trial-affiliation-delivery", Describe(exchanges));
    }

    [Fact]
    public async Task Trial_consent_delivery_and_acknowledgement_keep_their_recorded_bytes_and_digests()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database);
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner);
        await fixture.DrainAsync(source: true);
        await fixture.DrainAsync(source: false);
        using var observation = Capture(fixture);
        var exchanges = observation.Exchanges;

        Assert.Equal("Applied", (await ShopTrialTests.StartAndWaitAsync(owner, fixture.Trial.Accept())).Status);
        await fixture.DrainAsync(source: true);
        await fixture.DrainAsync(source: false);

        Assert.NotEmpty(exchanges);
        await goldens.Store.MatchAsync("trial-start-delivery", Describe(exchanges));
    }

    // Every signed call either host makes through the fixture transport, in the order the answers arrive.
    private static ExchangeObservation Capture(EntitlementDeliveryFixture fixture)
    {
        var exchanges = new List<Exchange>();
        async Task ObserveAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
        {
            var requestBody = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
            await response.Content.LoadIntoBufferAsync(ct);
            var responseBody = await response.Content.ReadAsByteArrayAsync(ct);
            lock (exchanges)
            {
                exchanges.Add(new Exchange(request.RequestUri!.AbsolutePath, requestBody,
                    request.Headers.Select(header => header.Key).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
                    (int)response.StatusCode,
                    response.Headers.Concat(response.Content.Headers)
                        .Where(header => header.Key is not ("Date" or "Server"))
                        .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(header => KeyValuePair.Create(header.Key, string.Join(", ", header.Value))).ToArray(),
                    responseBody));
            }
        }
        fixture.Transport.ResponseObserved += ObserveAsync;
        return new(fixture.Transport, exchanges, ObserveAsync);
    }

    private sealed class ExchangeObservation(EntitlementDeliveryTransport transport, List<Exchange> exchanges,
        Func<HttpRequestMessage, HttpResponseMessage, CancellationToken, Task> observer) : IDisposable
    {
        internal List<Exchange> Exchanges => exchanges;

        public void Dispose() => transport.ResponseObserved -= observer;
    }

    private static JsonObject Describe(IReadOnlyList<Exchange> exchanges)
    {
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < exchanges.Count; index++)
        {
            digests.TryAdd(SignedServiceAssertion.Digest(exchanges[index].RequestBody), $"{{sha256:{index + 1}.request}}");
            digests.TryAdd(SignedServiceAssertion.Digest(exchanges[index].ResponseBody), $"{{sha256:{index + 1}.response}}");
        }

        var snapshot = new WireResponseSnapshot();
        string Text(byte[] bytes) => snapshot.Text(NamedDigests(Encoding.UTF8.GetString(bytes), digests));
        var records = new JsonArray();
        foreach (var exchange in exchanges)
        {
            var headers = new JsonObject();
            foreach (var (name, value) in exchange.ResponseHeaders)
            {
                headers[name.ToLowerInvariant()] = name.EndsWith("-Proof", StringComparison.OrdinalIgnoreCase)
                    ? "{signature}"
                    : snapshot.Text(value);
            }

            records.Add(new JsonObject
            {
                ["path"] = snapshot.Text(exchange.Path),
                ["requestHeaders"] = new JsonArray(exchange.RequestHeaders.Select(name => (JsonNode?)name).ToArray()),
                ["requestBody"] = Text(exchange.RequestBody),
                ["status"] = exchange.Status,
                ["responseHeaders"] = headers,
                ["responseBody"] = Text(exchange.ResponseBody),
            });
        }

        return new JsonObject { ["exchanges"] = records };
    }

    // The merchant stamps appliedAt from the wall clock; every other instant comes from the fixture clocks.
    private static string NamedDigests(string text, Dictionary<string, string> digests) =>
        WallClockInstant().Replace(
            Sha256Hex().Replace(text, match => digests.GetValueOrDefault(match.Value.ToLowerInvariant(), "{sha256:other}")),
            "\"appliedAt\":\"{wall-clock}\"");

    [GeneratedRegex("\"appliedAt\":\"[^\"]+\"")]
    private static partial Regex WallClockInstant();

    [GeneratedRegex("(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])")]
    private static partial Regex Sha256Hex();
}
