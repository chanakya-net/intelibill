using Intelibill.Tests.Observability;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using Intelibill.Licensing.Api.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;

namespace Intelibill.Licensing.Api.Unit.Tests.Observability;

/// <summary>
/// Licensing traces a request and the HTTP calls it makes without their query strings, headers or bodies: a sentinel in
/// each reaches neither a span where an exporter would see it nor an activity a listener on every source sees.
/// </summary>
[Collection(ActivityCaptureTests.Name)]
public sealed class LicensingTelemetryRedactionTests : IAsyncLifetime
{
    private const string Sentinel = "SENTINEL-telemetry-3a90d5";
    private readonly ConcurrentQueue<(string TraceId, string Text)> _anySource = new();
    private readonly CapturingSpans _processor = new();
    private ActivityListener? _listener;
    private Uri _providerAddress = null!; // Set in InitializeAsync, before any test runs.
    private WebApplication _provider = null!; // Set in InitializeAsync, before any test runs.
    private WebApplication _host = null!; // Set in InitializeAsync, before any test runs.

    public async ValueTask InitializeAsync()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _anySource.Enqueue((activity.TraceId.ToHexString(), CapturingSpans.Describe(activity))),
        };
        ActivitySource.AddActivityListener(_listener);
        _provider = await StartProviderAsync();
        _providerAddress = new Uri(_provider.Services.GetRequiredService<IServer>().Features
            .GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());
        _host = await ProbeHosts.StartAsync(
            services: services => services
                .AddHttpClient()
                .ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(_processor)),
            map: app => app.MapGet("/telemetry/call", (IHttpClientFactory clients) => CallProviderAsync(clients, _providerAddress)),
            builder: builder => builder.Services.AddLicensingTelemetry());
    }

    public async ValueTask DisposeAsync()
    {
        _listener?.Dispose();
        await _host.DisposeAsync();
        await _provider.DisposeAsync();
        _processor.Dispose();
    }

    [Fact]
    public async Task A_request_and_its_outbound_call_are_traced_without_queries_headers_or_bodies()
    {
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/telemetry/call?search={Sentinel}");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        request.Headers.Add("Authorization", "Bearer " + Sentinel);

        using var response = await _host.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var spans = await _processor.TraceAsync(traceId, "/telemetry/call");
        var client = Assert.Single(spans, span => span.Kind == ActivityKind.Client).Text;
        Assert.Contains($"url.full={new Uri(_providerAddress, "/provider/orders")}\n", client + "\n", StringComparison.Ordinal);
        Assert.Contains(spans, span => span.Kind == ActivityKind.Server && span.Text.Contains("/telemetry/call", StringComparison.Ordinal));
        Assert.All(spans, span => Assert.DoesNotContain("url.query", span.Text, StringComparison.Ordinal));
        Assert.All(spans, span => Assert.DoesNotContain(Sentinel, span.Text, StringComparison.Ordinal));
        var activities = _anySource.Where(activity => activity.TraceId == traceId).Select(activity => activity.Text).ToArray();
        Assert.True(activities.Length > 2, "The outbound call recorded no activity under the request.");
        Assert.All(activities, activity => Assert.DoesNotContain(Sentinel, activity, StringComparison.Ordinal));
    }

    /// <summary>Calls the provider the way a signed client or a payment gateway does: a secret in each part of the call.</summary>
    private static async Task<IResult> CallProviderAsync(IHttpClientFactory clients, Uri provider)
    {
        using var call = new HttpRequestMessage(HttpMethod.Post, new Uri(provider, $"/provider/orders?key_secret={Sentinel}"))
        {
            Content = new StringContent($$"""{"payer":"{{Sentinel}}"}""", Encoding.UTF8, "application/json"),
        };
        call.Headers.Add("Authorization", "Bearer " + Sentinel);
        call.Headers.Add("X-Intelibill-Coverage-Transfer-Proof", Sentinel);
        using var client = clients.CreateClient();
        using var answer = await client.SendAsync(call);
        return Results.StatusCode((int)answer.StatusCode);
    }

    /// <summary>A payment provider or merchant peer on a loopback socket, so the call goes through the HTTP handler.</summary>
    private static async Task<WebApplication> StartProviderAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var provider = builder.Build();
        provider.MapPost("/provider/orders", () => Results.Ok());
        await provider.StartAsync();
        return provider;
    }

}
