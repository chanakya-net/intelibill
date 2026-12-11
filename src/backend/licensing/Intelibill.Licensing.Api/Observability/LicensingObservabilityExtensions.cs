using System.Diagnostics;
using Intelibill.Shared.Web.Logging;
using Intelibill.Shared.Web.Observability;
using Microsoft.Extensions.Options;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Intelibill.Licensing.Api.Observability;

public static class LicensingObservabilityExtensions
{
    private const string ServiceName = "intelibill-licensing";

    /// <summary>
    /// Serilog for every log producer in the host — requests, background workers, audit
    /// failures — with each sink behind the shared redactor.
    /// </summary>
    public static WebApplicationBuilder AddLicensingSerilog(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<LicensingLoggingOptions>()
            .Bind(builder.Configuration.GetSection(LicensingLoggingOptions.SectionName))
            .Validate(options => options.IsValid(), "Observability:Logging needs a Serilog level and a positive buffer size.")
            .ValidateOnStart();

        // Multiple hosts can run in one process. Bind each logger to that host's sinks.
        builder.Host.UseSerilog((_, services, config) =>
        {
            var logging = services.GetRequiredService<IOptions<LicensingLoggingOptions>>().Value;
            config
                .MinimumLevel.Is(logging.Level)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", "InteliBill.Licensing")
                .WriteToRedactedSinks(
                    services,
                    new LogEventRedactor(maskPersonalData: logging.EnablePiiMasking),
                    logging.AsyncBufferSize,
                    redacted => redacted.Console(new CompactJsonFormatter()));
        }, preserveStaticLogger: true);

        return builder;
    }

    /// <summary>
    /// Traces of requests, outbound HTTP calls, EF Core commands and Wolverine dispatch, as the merchant API traces them.
    /// No span keeps a query string: a provider search or an identity call can put a person or a secret there.
    /// <see cref="SafeSpanProcessor"/> then removes SQL text, bound values and exception text before any exporter sees a
    /// span. No exporter is configured yet; one added later goes after <see cref="SafeSpanProcessor"/>.
    /// </summary>
    public static IServiceCollection AddLicensingTelemetry(this IServiceCollection services)
    {
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options => options.EnrichWithHttpRequest = DropQuery)
                .AddHttpClientInstrumentation(options => options.EnrichWithHttpRequestMessage = DropQuery)
                .AddEntityFrameworkCoreInstrumentation()
                .AddSource("Wolverine")
                .AddProcessor(new SafeSpanProcessor()));
        return services;
    }

    private static void DropQuery(Activity activity, HttpRequest request) => activity.SetTag("url.query", null);

    /// <summary>The called address without its user information or query.</summary>
    private static void DropQuery(Activity activity, HttpRequestMessage request)
    {
        if (request.RequestUri is { IsAbsoluteUri: true } address)
        {
            activity.SetTag("url.full", address.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped));
        }
    }
}
