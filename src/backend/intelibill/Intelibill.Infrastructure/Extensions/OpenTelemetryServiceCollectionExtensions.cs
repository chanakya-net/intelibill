using System.Diagnostics.Metrics;
using System.Net.Http;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Observability;
using Intelibill.Shared.Web.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Polly;
using Polly.CircuitBreaker;
using Serilog;

namespace Intelibill.Infrastructure.Extensions;

public static class OpenTelemetryServiceCollectionExtensions
{
    private const string OtlpTraceHttpClientName = "OtlpTraceExporter";
    private const string OtlpMetricHttpClientName = "OtlpMetricExporter";
    public const string ApplicationMeterName = "InteliBill.Application";

#pragma warning disable CA1062 // An explicit null guard on configuration would change exception behavior.
#pragma warning disable CA1506 // Keep provider registration and exporter ordering intact.
    public static IServiceCollection AddInteliBillOpenTelemetry(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var observabilityOpts = configuration
            .GetSection(ObservabilityOptions.SectionName)
            .Get<ObservabilityOptions>() ?? new ObservabilityOptions();

        var cbOpts = configuration
            .GetSection(CircuitBreakerOptions.SectionName)
            .Get<CircuitBreakerOptions>() ?? new CircuitBreakerOptions();

        var newRelic = observabilityOpts.NewRelic;
        var tracingOpts = observabilityOpts.Tracing;
        var metricsOpts = observabilityOpts.Metrics;

        if (tracingOpts.EnableW3CPropagation)
        {
            Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([
                new TraceContextPropagator(),
                new BaggagePropagator()
            ]));
        }

        AddExporterClients(services, newRelic, cbOpts);

        // Custom application meter — injected by application code
#pragma warning disable CA2000 // The registered meter has application lifetime.
        services.AddSingleton(new Meter(ApplicationMeterName));
#pragma warning restore CA2000
        services.AddSingleton<RequestTelemetryMetrics>();

        services
            .AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(
                    serviceName: newRelic.ServiceName,
                    serviceVersion: newRelic.ServiceVersion)
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment"] = newRelic.Environment
                }))
            .WithTracing(builder => builder
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = static context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation(
                    options => options.FilterHttpRequestMessage = request => !ContainsIdentitySecret(request.RequestUri))
                .AddEntityFrameworkCoreInstrumentation()
                .AddSource("Wolverine")
                .SetSampler(new ParentBasedSampler(
                    new TraceIdRatioBasedSampler(tracingOpts.SamplingRatio)))
                // Before the exporter: processors run in the order they are added.
                .AddProcessor(new SafeSpanProcessor())
                .AddOtlpExporter(o =>
                {
                    o.Protocol = OtlpExportProtocol.HttpProtobuf;
                    o.Endpoint = new Uri($"{newRelic.OtlpEndpoint.TrimEnd('/')}/v1/traces");
                }))
            .WithMetrics(builder =>
            {
                builder
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddMeter(ApplicationMeterName);

                if (metricsOpts.EnableRuntimeMetrics)
                {
                    builder.AddRuntimeInstrumentation();
                }

                builder.AddOtlpExporter(o =>
                {
                    o.Protocol = OtlpExportProtocol.HttpProtobuf;
                    o.Endpoint = new Uri($"{newRelic.OtlpEndpoint.TrimEnd('/')}/v1/metrics");
                });
            });

        return services;
    }
#pragma warning restore CA1506
#pragma warning restore CA1062
    internal static bool ContainsIdentitySecret(Uri? uri)
    {
        var query = uri?.Query ?? string.Empty;
        return query.Contains("access_token=", StringComparison.OrdinalIgnoreCase) ||
            query.Contains("input_token=", StringComparison.OrdinalIgnoreCase) ||
            query.Contains("client_secret=", StringComparison.OrdinalIgnoreCase) ||
            query.Contains("code=", StringComparison.OrdinalIgnoreCase);
    }


    private static void AddExporterClients(IServiceCollection services, NewRelicOptions newRelic, CircuitBreakerOptions cbOpts)
    {
        // The OTLP exporter resolves these built-in named clients on .NET 8+.
        foreach (var clientName in new[] { OtlpTraceHttpClientName, OtlpMetricHttpClientName })
        {
            services
                .AddHttpClient(clientName, client =>
                    client.DefaultRequestHeaders.Add("api-key", newRelic.ApiKey))
                .AddResilienceHandler("otlp-circuit-breaker", pipeline =>
                    pipeline.AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
                    {
                        FailureRatio = cbOpts.FailureThreshold / 100.0,
                        SamplingDuration = TimeSpan.FromSeconds(cbOpts.SamplingDurationSeconds),
                        MinimumThroughput = cbOpts.MinimumThroughput,
                        BreakDuration = TimeSpan.FromSeconds(cbOpts.BreakDurationSeconds),
                        OnOpened = _ =>
                        {
                            Log.Warning("New Relic OTLP endpoint unavailable — circuit open. Telemetry dropped.");
                            return ValueTask.CompletedTask;
                        }
                    }));
        }
    }
}
