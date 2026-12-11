using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Exact request and answer bytes, with their SHA-256 digests, for every signed service route in both
/// directions: the merchant receivers licensing calls and the licensing receivers the merchant calls. Each
/// route is called unsigned, with a valid assertion over a fixed body, and with a valid signature bound to
/// another path. Answer bodies and headers are kept byte for byte; only signatures and per-call assertion
/// claims (jti, iat, nbf, exp) are replaced. Recorded in <c>wire-contracts/signed/</c>.
/// </summary>
public sealed partial class SignedWireBytesTests(LicensingPostgreSqlFixture database, SignedWireBytesTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<SignedWireBytesTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Merchant { get; } = new("merchant-receivers", "signed");
        internal ScenarioGoldens Licensing { get; } = new("licensing-receivers", "signed");

        public async ValueTask DisposeAsync()
        {
            await Merchant.DisposeAsync();
            await Licensing.DisposeAsync();
        }
    }

    private const string SourceKeyId = "fixture-snapshot";
    private const string MerchantKeyId = "fixture-merchant";
    private const string FixedBody = """{"schemaVersion":1}""";
    private static readonly HashSet<string> TransportHeaders = new(StringComparer.OrdinalIgnoreCase) { "Date", "Server" };

    // Literal paths: these are the bytes on the wire, so a renamed constant must not move them.
    private static readonly string[] MerchantReceivers =
    [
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
    ];

    private static readonly string[] LicensingEventReceivers =
    [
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
    ];

    // Signed with the merchant's own delegation-style token, not a service assertion: called unsigned only.
    private static readonly string[] LicensingDelegatedReceivers =
    [
        "/internal/licensing/v1/customer/affiliation-decisions",
        "/internal/licensing/v1/customer/shop-trial-consents",
    ];

    [Fact]
    public async Task Merchant_receivers_answer_licensing_with_the_recorded_bytes()
    {
        using var source = TestRsaKeys.Create(TestRsaKeyPurpose.EntitlementSource);
        using var merchantKey = TestRsaKeys.Create(TestRsaKeyPurpose.EntitlementMerchant);
        using var signing = await BillingDelegationFixture.CreateAsync(database);
        await database.PrepareMerchantAsync(signing.Slot!);
        await using var merchant = signing.MerchantApi(settings: Settings(merchantKey, source, licensing: false));
        using var client = merchant.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var path in MerchantReceivers)
        {
            await MatchAsync(goldens.Merchant, client, path, "unsigned", token: null);
            var token = await SignAsync(SignedServiceAssertion.LicensingDelivery, SourceKeyId, path, source, TimeProvider.System);
            await MatchAsync(goldens.Merchant, client, path, "signed", token);
            var misbound = await SignAsync(SignedServiceAssertion.LicensingDelivery, SourceKeyId, path + "-other", source,
                TimeProvider.System);
            await MatchAsync(goldens.Merchant, client, path, "signed-for-another-path", misbound);
        }
    }

    [Fact]
    public async Task Licensing_receivers_answer_the_merchant_with_the_recorded_bytes()
    {
        using var source = TestRsaKeys.Create(TestRsaKeyPurpose.EntitlementSource);
        using var merchantKey = TestRsaKeys.Create(TestRsaKeyPurpose.EntitlementMerchant);
        using var signing = await BillingDelegationFixture.CreateAsync(database);
        var settings = signing.LicensingSettings();
        foreach (var (key, value) in Settings(source, merchantKey, licensing: true))
        {
            settings[key] = value;
        }

        await using var licensing = signing.LicensingApi(settings: settings);
        using var client = licensing.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var path in LicensingEventReceivers)
        {
            await MatchSignedAsync(client, path, SignedServiceAssertion.MerchantEvents, merchantKey, signing.Clock);
        }

        await MatchSignedAsync(client, "/internal/licensing/v1/shop-registrations", SignedServiceAssertion.ShopRegistrations,
            merchantKey, signing.Clock);
        foreach (var path in LicensingDelegatedReceivers)
        {
            await MatchAsync(goldens.Licensing, client, path, "unsigned", token: null);
        }
    }

    private async Task MatchSignedAsync(HttpClient client, string path, ServiceAssertionPurpose purpose, RSA key,
        TimeProvider clock)
    {
        await MatchAsync(goldens.Licensing, client, path, "unsigned", token: null);
        await MatchAsync(goldens.Licensing, client, path, "signed", await SignAsync(purpose, MerchantKeyId, path, key, clock));
        var misbound = await SignAsync(purpose, MerchantKeyId, path + "-other", key, clock);
        await MatchAsync(goldens.Licensing, client, path, "signed-for-another-path", misbound);
    }

    private static async Task MatchAsync(ScenarioGoldens store, HttpClient client, string path, string variant, string? token)
    {
        var body = Encoding.UTF8.GetBytes(FixedBody);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        var answer = await response.Content.ReadAsByteArrayAsync();
        // A problem body carries the request's trace ID; it is the only part of an answer that changes per call.
        var answerText = TraceId().Replace(Encoding.UTF8.GetString(answer), "\"traceId\":\"{traceId}\"");

        await store.MatchAsync($"{path} {variant}", new JsonObject
        {
            ["request"] = new JsonObject
            {
                ["method"] = "POST",
                ["path"] = path,
                ["contentType"] = "application/json",
                ["body"] = FixedBody,
                ["bodySha256"] = SignedServiceAssertion.Digest(body),
                ["assertion"] = token is null ? null : DescribeAssertion(token),
            },
            ["response"] = new JsonObject
            {
                ["status"] = (int)response.StatusCode,
                ["headers"] = ExactHeaders(response),
                ["body"] = answerText,
                ["bodySha256"] = SignedServiceAssertion.Digest(Encoding.UTF8.GetBytes(answerText)),
            },
        });
    }

    private static JsonObject ExactHeaders(HttpResponseMessage response)
    {
        var headers = new JsonObject();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers)
                     .Where(header => !TransportHeaders.Contains(header.Key))
                     .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase))
        {
            var value = string.Join(", ", values);
            headers[name.ToLowerInvariant()] = name.EndsWith("-Proof", StringComparison.OrdinalIgnoreCase) ? "{signature}" : value;
        }

        return headers;
    }

    // The assertion is built by the shared signer; its fixed parts are recorded and the per-call ones named.
    private static JsonObject DescribeAssertion(string token)
    {
        var parts = token.Split('.');
        var header = JsonNode.Parse(Base64UrlDecode(parts[0]))!.AsObject();
        var claims = JsonNode.Parse(Base64UrlDecode(parts[1]))!.AsObject();
        foreach (var name in new[] { "jti", "iat", "nbf", "exp" })
        {
            if (claims.ContainsKey(name))
            {
                claims[name] = "{" + name + "}";
            }
        }

        return new JsonObject { ["header"] = header, ["claims"] = claims };
    }

    [GeneratedRegex("\"traceId\":\"[^\"]*\"")]
    private static partial Regex TraceId();

    private static byte[] Base64UrlDecode(string text) => System.Buffers.Text.Base64Url.DecodeFromChars(text);

    private static Task<string> SignAsync(ServiceAssertionPurpose purpose, string keyId, string path, RSA key,
        TimeProvider clock) =>
        SignedServiceAssertion.SignAsync(purpose, keyId, path, Encoding.UTF8.GetBytes(FixedBody), clock,
            (input, _) => ValueTask.FromResult(key.SignData(input, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)),
            CancellationToken.None);

    private static Dictionary<string, string?> Settings(RSA local, RSA peer, bool licensing)
    {
        var section = EntitlementSnapshotsV1.Section;
        return new Dictionary<string, string?>
        {
            [$"{section}:Enabled"] = "true",
            [$"{section}:PeerOrigin"] = licensing ? "https://merchant.test" : "https://licensing.test",
            [$"{section}:LocalKeyId"] = licensing ? SourceKeyId : MerchantKeyId,
            [$"{section}:LocalPrivateKeyPem"] = local.ExportPkcs8PrivateKeyPem(),
            [$"{section}:PublicKeys:{(licensing ? MerchantKeyId : SourceKeyId)}"] = peer.ExportSubjectPublicKeyInfoPem(),
        };
    }
}
