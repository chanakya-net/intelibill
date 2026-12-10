using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Serilog.Core;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// What a request carries and what the host is configured with stays out of everything licensing writes about the
/// request: a request body, a bearer token, signed and proof headers, a query string, a provider webhook payload and its
/// secret, and the database connection settings reach neither a log sink, nor a span where an exporter would see it,
/// nor an activity a listener on every source sees. Each request names its own trace through <c>traceparent</c>, so
/// spans of other tests' hosts in this process are left out.
/// </summary>
public sealed class LicensingLogSafetyTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Sentinel = "SENTINEL-log-safety-4e7d21";
    private const string WebhookSecret = Sentinel + "-webhook-secret";
    private const string Webhook = "/api/payments/webhooks/development-simulator";
    private const string WebhookGrant = """
        GRANT EXECUTE ON FUNCTION public.receive_gateway_inbox_event(
            uuid,text,text,text,text,text,text,text,text,bytea,bytea,timestamptz) TO licensing_runtime;
        """;

    [Fact]
    public async Task Request_secrets_reach_no_log_span_or_activity()
    {
        var name = "log_safety_" + Guid.NewGuid().ToString("N");
        await database.CreateMigratedLicensingDatabaseAsync(name);
        await LicensingPostgreSqlFixture.ExecuteAsync(
            database.Login(name, LicensingPostgreSqlFixture.MigratorRole),
            LicensingPostgreSqlFixture.SignInRuntimeGrants + WebhookGrant);
        using var capture = new Capture();
        await using var api = capture.Host(database.Login(name, LicensingPostgreSqlFixture.RuntimeRole), new()
        {
            ["Payments:Mode"] = "LocalSimulator",
            ["Payments:ReconcileInBackground"] = "false",
            ["Payments:Simulator:WebhookSecret"] = WebhookSecret,
        });
        using var client = api.CreateClient();

        var stored = await SendAsync(client, SignedWebhook(WebhookSecret));
        var forged = await SendAsync(client, SignedWebhook(signature: Sentinel));
        var delegated = await SendAsync(client, Post("/internal/licensing/v1/customer/accounts",
            ("Authorization", "Bearer " + Sentinel), ("X-Billing-Request-Id", Sentinel)));
        var signed = await SendAsync(client, Post("/internal/licensing/v1/merchant-events/coverage-transfer-consent",
            ("Authorization", "Bearer " + Sentinel), ("X-Intelibill-Coverage-Transfer-Proof", Sentinel)));
        var provider = await SendAsync(client, ProviderRead());

        Assert.Equal(HttpStatusCode.NoContent, stored.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, delegated.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, signed.Status);
        Assert.True(provider.Status != HttpStatusCode.OK, $"The provider read answered {provider.Status}.");
        var spans = await capture.SpansAsync(stored.TraceId);
        output.WriteLine(spans);
        output.WriteLine(await capture.SpansAsync(provider.TraceId));
        // The stored delivery wrote the sentinel event id through EF Core, inside a Wolverine dispatch.
        Assert.Contains("db.system", spans, StringComparison.Ordinal);
        Assert.Contains("Wolverine", spans, StringComparison.Ordinal);
        await capture.AssertAbsentAsync(Sentinel, stored, forged, delegated, signed, provider);
    }

    [Fact]
    public async Task Successful_signed_and_delegated_requests_keep_their_credentials_out_of_logs_and_spans()
    {
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        using var transport = new EntitlementDeliveryTransport();
        using var capture = new Capture();
        var settings = fixture.LicensingSettings();
        transport.AddSettings(settings, licensing: true);
        await using var api = capture.Host(fixture.Runtime, settings, fixture.Clock);
        using var client = api.CreateClient();
        var shop = new ShopRegistrationV1(1, Guid.NewGuid(), Guid.NewGuid(), 1, Sentinel, Sentinel, "SHP-1234-5678");
        var body = JsonSerializer.SerializeToUtf8Bytes(shop, EntitlementSnapshotsV1.Json);
        var registration = await transport.SignedAsync(body, fixture.Clock, merchant: true,
            path: ShopRegistrationV1.Path, purpose: SignedServiceAssertion.ShopRegistrations);
        var serviceToken = registration.Headers.Authorization!.Parameter!;
        var signed = await SendAsync(client, registration);
        var assertion = BillingAccountsFixture.Sign(fixture, Guid.NewGuid(), BillingAccountsFixture.List, []);
        var read = new HttpRequestMessage(HttpMethod.Get, BillingAccountsFixture.AccountsPath);
        read.Headers.Add("Authorization", "Bearer " + assertion.Token);
        read.Headers.Add(BillingDelegationFixture.RequestHeader, assertion.Request.ToString("D"));
        var delegated = await SendAsync(client, read);

        Assert.Equal(HttpStatusCode.OK, signed.Status);
        Assert.Equal(HttpStatusCode.OK, delegated.Status);
        foreach (var sent in new[] { signed, delegated })
        {
            var spans = await capture.SpansAsync(sent.TraceId);
            Assert.Contains("db.system", spans, StringComparison.Ordinal);
            Assert.Contains("Wolverine", spans, StringComparison.Ordinal);
        }

        await capture.AssertAbsentAsync(Sentinel, signed, delegated);
        await capture.AssertAbsentAsync(serviceToken, signed, delegated);
        await capture.AssertAbsentAsync(assertion.Token, signed, delegated);
    }

    [Fact]
    public async Task Connection_settings_reach_no_log_span_or_activity_when_storage_fails()
    {
        using var capture = new Capture();
        var unreachable = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 1,
            // EF Core's own connection error names the database and the server: an address, not a credential.
            Database = "log_safety_unreachable",
            Username = Sentinel + "-user",
            Password = Sentinel + "-password",
        };
        await using var api = capture.Host(unreachable, new());
        using var client = api.CreateClient();

        var read = await SendAsync(client, ProviderRead());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, read.Status);
        await capture.Logs.WaitForAsync("StorageUnavailable");
        output.WriteLine(await capture.SpansAsync(read.TraceId));
        await capture.AssertAbsentAsync(unreachable.Password, read);
        // Npgsql's own activity source, which no licensing tracer subscribes to, names the user in its connection string.
        await capture.AssertNotWrittenAsync(unreachable.Username, read);
    }

    private static HttpRequestMessage SignedWebhook(string secret = WebhookSecret, string? signature = null)
    {
        var body = $$"""{"kind":"PaymentCaptured","orderReference":"dev_order_{{Sentinel}}","payer":"{{Sentinel}}"}""";
        var request = new HttpRequestMessage(HttpMethod.Post, Webhook)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Intelibill-Event-Id", Sentinel + "-event");
        request.Headers.Add("X-Intelibill-Webhook-Signature", signature ?? Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))));
        return request;
    }

    private static HttpRequestMessage Post(string path, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent($$"""{"name":"{{Sentinel}}","token":"{{Sentinel}}"}""", Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }

    private static HttpRequestMessage ProviderRead()
    {
        var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession, "?search=" + Sentinel);
        request.Headers.Add("Cookie", "intelibill_admin_session=" + Sentinel);
        return request;
    }

    private static async Task<Sent> SendAsync(HttpClient client, HttpRequestMessage request)
    {
        using (request)
        {
            var traceId = ActivityTraceId.CreateRandom().ToHexString();
            request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
            using var response = await client.SendAsync(request);
            Assert.DoesNotContain(Sentinel, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            return new(response.StatusCode, traceId);
        }
    }

    /// <summary>One request's answer and the trace it named.</summary>
    private sealed record Sent(HttpStatusCode Status, string TraceId);

    /// <summary>The host's log sink, the spans at the exporter position, and every activity in this process.</summary>
    private sealed class Capture : IDisposable
    {
        private readonly ConcurrentQueue<(string TraceId, string Text)> _activities = new();
        private readonly ActivityListener _listener;

        internal Capture()
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = _ => true,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity => _activities.Enqueue((activity.TraceId.ToHexString(), Describe(activity))),
            };
            ActivitySource.AddActivityListener(_listener);
        }

        internal AdminInvitationTests.CapturedLogs Logs { get; } = new();

        internal ExportedSpans Exported { get; } = new();

        internal LicensingApiFactory Host(NpgsqlConnectionStringBuilder runtime, Dictionary<string, string?> settings,
            TimeProvider? clock = null) =>
            // The suite turns the tracing SDK off for every host (TestHostModuleInitializer); this host traces.
            new(
                runtime,
                clock: clock,
                settings: new Dictionary<string, string?>(settings) { ["OTEL_SDK_DISABLED"] = "false" },
                configure: services =>
            {
                ClaimsOnlyProviderSession.Use(services);
                services.AddSingleton<ILogEventSink>(Logs);
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(Exported));
            });

        internal Task<string> SpansAsync(string traceId) => Exported.WaitForServerSpanAsync(traceId);

        /// <summary>The secret is in no log event, no exported span and no activity of the requests' traces.</summary>
        internal async Task AssertAbsentAsync(string secret, params Sent[] requests)
        {
            await AssertNotWrittenAsync(secret, requests);
            foreach (var request in requests)
            {
                var activities = _activities.Where(activity => activity.TraceId == request.TraceId).ToArray();
                Assert.NotEmpty(activities);
                Assert.All(activities, activity => Assert.DoesNotContain(secret, activity.Text, StringComparison.Ordinal));
            }
        }

        /// <summary>The secret is in no log event and no exported span of the requests' traces.</summary>
        internal async Task AssertNotWrittenAsync(string secret, params Sent[] requests)
        {
            foreach (var request in requests)
                Assert.DoesNotContain(secret, await Exported.WaitForServerSpanAsync(request.TraceId), StringComparison.Ordinal);
            Assert.NotEmpty(Logs.Events);
            Assert.All(Logs.Events, entry => Assert.DoesNotContain(secret, entry, StringComparison.Ordinal));
        }

        public void Dispose()
        {
            _listener.Dispose();
            Exported.Dispose();
        }
    }

    /// <summary>Registered after the licensing processors, so it sees each span where an exporter would.</summary>
    private sealed class ExportedSpans : BaseProcessor<Activity>
    {
        private readonly ConcurrentQueue<(string TraceId, ActivityKind Kind, string Text)> _spans = new();

        public override void OnEnd(Activity data)
        {
            ArgumentNullException.ThrowIfNull(data);
            _spans.Enqueue((data.TraceId.ToHexString(), data.Kind, Describe(data)));
        }

        /// <summary>Every exported span of the trace, once its server span has ended.</summary>
        internal async Task<string> WaitForServerSpanAsync(string traceId)
        {
            bool Ended() => _spans.Any(span => span.TraceId == traceId && span.Kind == ActivityKind.Server);
            for (var attempt = 0; attempt < 50 && !Ended(); attempt++)
                await Task.Delay(100);
            Assert.True(Ended(), $"No server span for trace {traceId} reached the exporter position.");
            return string.Join("\n\n", _spans.Where(span => span.TraceId == traceId).Select(span => span.Text));
        }
    }

    /// <summary>The source, kind, name, status, every tag, and every event with its tags.</summary>
    private static string Describe(Activity activity) => string.Join('\n',
        [
            $"{activity.Source.Name} {activity.Kind} {activity.DisplayName} {activity.Status} {activity.StatusDescription}",
            .. activity.TagObjects.Select(tag => $"  {tag.Key}={tag.Value}"),
            .. activity.Events.SelectMany(activityEvent => activityEvent.Tags
                .Select(tag => $"  event {activityEvent.Name}: {tag.Key}={tag.Value}")),
        ]);
}
