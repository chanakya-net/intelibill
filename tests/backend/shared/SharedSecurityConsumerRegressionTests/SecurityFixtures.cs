using System.Globalization;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Intelibill.SharedSecurityConsumerRegressionTests;

internal static class SecurityFixtures
{
    internal const string Password = "SharedSecurity-Fixture-Password!";
    // Stored cost-12 bcrypt vector generated independently of the application.
    internal const string PasswordHash = "$2y$12$rP5qHoxZiupgr7c5ij0gvOwh7EFPtr2lySB/wa7ZwDr7CSlgbsPrW";
    internal const string LegacyToken = "SharedSecurity-legacy-refresh-fixture-secret-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    internal const string LegacyHash = "8AA49639884FB503AB65C519C299FE0B26C8AEA3951C4DC3AD34A5D43A8B03E4";
    internal static readonly (string Token, string Hash) LegacyBeforeExpiry =
        ("SharedSecurity-legacy-refresh-fixture-secret-before-expiry", "57627890E9B7E5A70826FCFF1BC4CEE551CF8712498A22D2F4EED2B59805C990");
    internal static readonly (string Token, string Hash) LegacyAtExpiry =
        ("SharedSecurity-legacy-refresh-fixture-secret-at-expiry", "976B792E692407117F1B956FDF6D8CAE0F85C9AF559C41FCAAB843F335B4ECF1");
    internal static readonly (string Token, string Hash) LegacyConcurrent =
        ("SharedSecurity-legacy-refresh-fixture-secret-concurrent", "DF1C90DCA042D9FF4AB8307DB8506480AFC460829053E28CFBF801FA790CD9FB");
    internal const string MerchantIssuer = "https://shared-security-merchant.test";
    internal const string MerchantAudience = "shared-security-merchant-fixture";
    internal const string MerchantKey = "shared-security-merchant-fixture-signing-key-never-deploy";
    internal const string LicensingIssuer = "https://shared-security-licensing.test";
    internal const string LicensingAudience = "shared-security-licensing-fixture";
    internal const string LicensingKey = "shared-security-licensing-fixture-signing-key-never-deploy";

    internal static string Root { get; } = FindRoot();

    internal static HttpClient HttpsClient<T>(WebApplicationFactory<T> factory) where T : class =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    internal static void Configure(
        IWebHostBuilder builder, string project, string section, NpgsqlConnectionStringBuilder database,
        string environment, Dictionary<string, string?>? settings = null)
    {
        settings ??= [];
        settings[section + ":Host"] = database.Host;
        settings[section + ":Port"] = database.Port.ToString(CultureInfo.InvariantCulture);
        settings[section + ":Database"] = database.Database;
        settings[section + ":Username"] = database.Username;
        settings[section + ":Password"] = database.Password;

        builder.UseContentRoot(Path.Combine(Root, project));
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}

internal sealed class MerchantHost(NpgsqlConnectionStringBuilder database) : WebApplicationFactory<global::Program>
{
    internal FixtureClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        SecurityFixtures.Configure(builder, "src/backend/intelibill/Intelibill.Api", "Database", database, "Development", new()
        {
            ["App:BaseUrl"] = SecurityFixtures.MerchantIssuer,
            ["Database:RequireRestrictedRuntimeRole"] = "true",
            ["Database:UseEntraAuth"] = "false",
            ["Email:Enabled"] = "false",
            ["PhoneAuth:Enabled"] = "false",
            ["Jwt:SigningMode"] = "Hmac",
            ["Jwt:Secret"] = SecurityFixtures.MerchantKey,
            ["Jwt:Issuer"] = SecurityFixtures.MerchantIssuer,
            ["Jwt:Audience"] = SecurityFixtures.MerchantAudience,
            ["RateLimiting:BucketKey"] = Convert.ToBase64String("shared-security rate limit key.."u8),
            ["Observability:NewRelic:ApiKey"] = "shared-security-fixture-only",
            ["Observability:NewRelic:OtlpEndpoint"] = "http://127.0.0.1:1",
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            var workers = services.Where(service => service.ServiceType == typeof(IHostedService)
                && service.ImplementationType?.Name is "IdentityMailWorker" or "IdentitySmsWorker").ToArray();
            foreach (var worker in workers)
            {
                services.Remove(worker);
            }
        });
    }
}

internal sealed class LicensingHost(NpgsqlConnectionStringBuilder database)
    : WebApplicationFactory<Intelibill.Licensing.Api.Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        SecurityFixtures.Configure(builder, "src/backend/licensing/Intelibill.Licensing.Api", "LicensingDatabase", database, "Testing");
        builder.ConfigureTestServices(services =>
        {
            // Testing runs Wolverine's Production profile, which loads the handler classes `codegen write` compiled
            // into the API. Unless this run generated them, compile at run time.
            if (Environment.GetEnvironmentVariable("INTEGRATION_TEST_PREGENERATED_HANDLERS") == "1")
            {
                return;
            }

            services.CritterStackDefaults(options =>
            {
                options.Production.GeneratedCodeMode = TypeLoadMode.Dynamic;
                options.Production.AssertAllPreGeneratedTypesExist = false;
            });
        });
    }
}

internal sealed class FixtureClock : TimeProvider
{
    private long _utcTicks = DateTimeOffset.UtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    internal void Set(DateTimeOffset instant) => Interlocked.Exchange(ref _utcTicks, instant.UtcTicks);
}
