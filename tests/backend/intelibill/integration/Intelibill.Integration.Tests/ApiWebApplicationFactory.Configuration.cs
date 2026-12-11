using System.Globalization;
using System.Net;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Integration;
using JasperFx;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class ApiWebApplicationFactory
#pragma warning restore CA1506
{
#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static void ConfigureAppSettings(
        IConfigurationBuilder configBuilder,
        PostgreSqlContainer container,
        string database,
        string runtimeConnectionString,
        bool enableIdentityMail,
        bool enablePhoneAuth,
        int? maxPoolSize,
        bool productionLockBudgets)
#pragma warning restore IB1004
    {
        configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:BaseUrl"] = "https://inventory.test",
            ["Email:Enabled"] = enableIdentityMail.ToString(),
            ["Email:Host"] = "localhost",
            ["Email:Port"] = "1025",
            ["Email:LocalCapture"] = "true",
            ["Email:FromEmail"] = "tests@intelibill.test",
            ["Email:FromName"] = "Integration tests",
            ["Identity:OutboxKey"] = IdentityTestMailbox.Key,
            ["Identity:PhoneCodeKey"] = IdentityTestPhone.CodeKey,
            ["PhoneAuth:Enabled"] = enablePhoneAuth.ToString(),
            ["PhoneAuth:LocalCapture"] = "true",
            ["ConnectionStrings:DefaultConnection"] = runtimeConnectionString,
            ["Database:Host"] = container.Hostname,
            ["Database:Port"] = container.GetMappedPublicPort(5432).ToString(CultureInfo.InvariantCulture),
            ["Database:Database"] = database,
            ["Database:Username"] = RestrictedRuntimeRole.Name,
            ["Database:Password"] = RestrictedRuntimeRole.Password,
            ["Jwt:Secret"] = "integration-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "inventory.ai.integration",
            ["Jwt:Audience"] = "inventory.ai.integration",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
            ["Jwt:RefreshTokenExpiryDays"] = "7",
            ["RateLimiting:BucketKey"] = RateLimitTestPeers.BucketKey,
            ["Audit:Provider"] = "Disabled",
        });

        // Tests that measure a lock budget itself keep production's values.
        if (!productionLockBudgets)
        {
            configBuilder.AddInMemoryCollection(TestDatabaseBudgets.Merchant);
        }

        if (maxPoolSize is not null)
        {
            configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:MaxPoolSize"] = maxPoolSize.Value.ToString(CultureInfo.InvariantCulture),
            });
        }
    }

    private static void ConfigureServicesCore(
        IServiceCollection services,
        Func<string> getMigratorConnectionString,
        Func<string> getRuntimeConnectionString,
        Func<bool> runtimeIdentityOutsideRequests,
        bool enableRealtimeRevocationWorker,
        Action<IServiceCollection>? configureTestServices)
    {
        ConfigureTestDbContext(services, getMigratorConnectionString, getRuntimeConnectionString, runtimeIdentityOutsideRequests);

        services.RemoveAll<IDistributedCache>();
        services.AddSingleton<IDistributedCache, NoOpDistributedCache>();

        // What the no-op cache gave every test before the limiter had a store of its own: no
        // limit at all, so a suite that signs in hundreds of times is not measuring the
        // limiter. Tests about rate limiting put PostgresRateLimitStore back.
        services.RemoveAll<IAtomicRateLimitStore>();
        services.AddSingleton<IAtomicRateLimitStore, UnlimitedRateLimitStore>();
        services.AddSingleton<IStartupFilter, RateLimitTestPeers.StartupFilter>();

        FastPasswordHashing.Use(services);
        services.ConfigureHttpClientDefaults(http => http.SetHandlerLifetime(Timeout.InfiniteTimeSpan));

        services.AddHttpClient("OtlpTraceExporter")
            .ConfigurePrimaryHttpMessageHandler(static () => new NoOpOtlpHandler());
        services.AddHttpClient("OtlpMetricExporter")
            .ConfigurePrimaryHttpMessageHandler(static () => new NoOpOtlpHandler());

        RemoveBackgroundWorkers(services, enableRealtimeRevocationWorker);
        services.RemoveAll<IEmailService>();
        services.AddSingleton<IEmailService, TestEmailService>();

        if (PregeneratedHandlers.Enabled)
        {
            // Same mode as the deployed image: load the handler classes that
            // `codegen write` compiled into the API instead of compiling them
            // again with Roslyn in every host this suite starts.
            services.CritterStackDefaults(options =>
            {
                options.Development.GeneratedCodeMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
                options.Development.AssertAllPreGeneratedTypesExist = true;
            });
        }

        configureTestServices?.Invoke(services);
    }

    private static void ConfigureTestDbContext(
        IServiceCollection services,
        Func<string> getMigratorConnectionString,
        Func<string> getRuntimeConnectionString,
        Func<bool> runtimeIdentityOutsideRequests)
    {
        services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
        services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
        services.RemoveAll<ApplicationDbContext>();

        services.AddDbContext<ApplicationDbContext>((sp, options) =>
        {
            // Requests authenticate as the restricted runtime role, so row-level
            // security is enforced over the whole API surface exactly as it is in
            // a deployed environment. A DbContext resolved outside a request — a
            // test's own inspection scope — stays on the owner identity, because
            // proving that a foreign shop's row was *not* read or changed needs a
            // view the policies do not filter. A test that is about the runtime
            // identity itself, rather than about inspecting rows, asks for it
            // everywhere with runtimeIdentityOutsideRequests: without that, it
            // would run against the owner's pool and prove nothing.
            var httpContextAccessor = sp.GetService<IHttpContextAccessor>();
            var connectionString = runtimeIdentityOutsideRequests() || httpContextAccessor?.HttpContext is not null
                ? getRuntimeConnectionString()
                : getMigratorConnectionString();

            options.UseNpgsql(connectionString)
                .AddInterceptors(sp.GetServices<IInterceptor>())
                .UseSnakeCaseNamingConvention()
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        });
    }

    private static void RemoveBackgroundWorkers(IServiceCollection services, bool enableRealtimeRevocationWorker)
    {
        foreach (var descriptor in services.Where(descriptor =>
            descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType?.Name is { } name
            && (DisabledBackgroundWorkers.Contains(name)
                || (!enableRealtimeRevocationWorker && name == "RealtimeRevocationWorker"))).ToArray())
        {
            services.Remove(descriptor);
        }
    }
}
