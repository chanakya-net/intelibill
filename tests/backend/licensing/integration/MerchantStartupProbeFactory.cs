using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Intelibill.Tests.Integration;

namespace Intelibill.Licensing.Integration.Tests;

internal sealed class MerchantStartupProbeFactory(
    NpgsqlConnectionStringBuilder runtime, string environment = "Testing",
    IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    : WebApplicationFactory<global::Program>
{
    private static readonly string[] ExporterNames = ["OtlpTraceExporter", "OtlpMetricExporter"];


    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseContentRoot(Path.Combine(ProjectPaths.Root, "src/backend/intelibill/Intelibill.Api"));
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(LicensingApiFactory.DatabaseSettings("Database", runtime));
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:BaseUrl"] = "https://merchant.test",
                ["Database:RequireRestrictedRuntimeRole"] = "true",
                ["Database:UseEntraAuth"] = "false",
                ["Email:Enabled"] = "false",
                ["PhoneAuth:Enabled"] = "false",
                ["Jwt:SigningMode"] = "Hmac",
                ["Jwt:Secret"] = "merchant-test-secret-key-at-least-32-chars",
                ["Jwt:Issuer"] = "merchant.test",
                ["Jwt:Audience"] = "merchant.test",
                // Fixtures freeze the merchant auth clock at start, so every token's iat is that instant while
                // JwtBearer checks exp against the real clock. A 15-minute default fails any fixture that runs longer
                // on a slow CI runner; 360 minutes matches GitHub's job ceiling, so a token outlives every run.
                ["Jwt:AccessTokenExpiryMinutes"] = "360",
                ["Observability:NewRelic:ApiKey"] = "test-only",
                // Merchant Serilog creates its own OTLP transport outside the named clients.
                ["Observability:NewRelic:OtlpEndpoint"] = "http://127.0.0.1:1",
                // Direct fixture pumps handle routine consent and trial deliveries; keep a short 50 ms
                // interval for the background-race tests without flooding idle pooled slots.
                ["MerchantDeliveryPolling:Interval"] = "00:00:00.050",
                // A parallel run can delay one in-process licensing reply past production's 5 s budget.
                ["MerchantBillingDelegation:RequestTimeout"] = "00:00:30",
                ["Audit:Provider"] = environment is "Development" or "Testing" ? "Disabled" : "Azure",
                ["Audit:BlobServiceUri"] = environment is "Development" or "Testing"
                    ? null
                    : "https://audit-probe.blob.core.windows.net",
                ["Audit:TableServiceUri"] = environment is "Development" or "Testing"
                    ? null
                    : "https://audit-probe.table.core.windows.net",
            });
            configuration.AddInMemoryCollection(TestDatabaseBudgets.Merchant);
            if (settings is not null)
            {
                configuration.AddInMemoryCollection(settings);
            }
        });
        ConfigureProbeServices(builder);
    }

    private void ConfigureProbeServices(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            foreach (var name in ExporterNames)
            {
                services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => new LocalTelemetrySink());
            }

            var mailWorkers = services.Where(service => service.ServiceType == typeof(IHostedService)
                && service.ImplementationType?.Name is "IdentityMailWorker" or "IdentitySmsWorker" or "AuditShipperWorker").ToArray();
            foreach (var worker in mailWorkers)
            {
                services.Remove(worker);
            }

            if (PregeneratedHandlers.Enabled)
            {
                services.CritterStackDefaults(options =>
                {
                    options.Development.GeneratedCodeMode = TypeLoadMode.Static;
                    options.Development.AssertAllPreGeneratedTypesExist = true;
                });
            }
            else
            {
                // The Production profile loads the classes `codegen write` compiled into the API. Only the
                // integration script generates them, so a plain `dotnet test` compiles at run time.
                services.CritterStackDefaults(options =>
                {
                    options.Production.GeneratedCodeMode = TypeLoadMode.Dynamic;
                    options.Production.AssertAllPreGeneratedTypesExist = false;
                });
            }

            TestHostResources.Configure(services);
            configure?.Invoke(services);
            // Lamar resolves unkeyed TimeProvider to the last descriptor; fail fast if a fixture registers a keyed clock last.
            var lastTimeProvider = services.LastOrDefault(service => service.ServiceType == typeof(TimeProvider));
            if (lastTimeProvider is { IsKeyedService: true })
            {
                throw new InvalidOperationException("Unkeyed TimeProvider must be registered after all keyed TimeProvider services.");
            }
        });
    }

    private sealed class LocalTelemetrySink : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
