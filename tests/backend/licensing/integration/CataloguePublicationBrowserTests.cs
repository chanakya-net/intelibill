using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class CataloguePublicationBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [CataloguePublicationBrowserFact]
    [Trait("Category", "Browser")]
    public async Task PublicationAndSuccessorAreVisibleWithoutChangingExistingTerms()
#pragma warning restore CA1506
    {
        using var slot = await database.AcquireSlotAsync();
        await database.PrepareMerchantAsync(slot);
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync(slot);
        using var signing = new BillingDelegationFixture(database, runtime.Database!, slot);
        await using var licensing = new LicensingApiFactory(runtime, settings: Settings(signing));
        licensing.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var licensingClient = licensing.CreateClient();
        await using var merchant = signing.MerchantApi(licensingClient.BaseAddress!.AbsoluteUri);
        merchant.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var merchantClient = merchant.CreateClient();
        var email = BillingAccountsFixture.UniqueEmail();
        await SeedShopAsync(database, slot, await BillingDelegationTests.SeedMerchantAsync(merchant.Services, email));

        var bootstrap = database.Bootstrap(runtime.Database);
        await CataloguePublicationTests.SeedCoverageAsync(bootstrap);
        var coverage = await CoverageAsync(bootstrap);

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var adminRoot = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");
        await using var adminWeb = await StartAdminWebAsync(adminRoot, licensingClient.BaseAddress!, timeout.Token);
        using var staging = new MerchantWebBuild(Path.Combine(ProjectPaths.Root, "src/frontend/intelibill"));
        await using var merchantWeb = await StartMerchantWebAsync(staging.Root, merchantClient.BaseAddress!, timeout.Token);
        var evidence = Directory.CreateTempSubdirectory("intelibill-catalogue-publication-").FullName;
        var proof = await WriteBootstrapProofAsync(licensing.Services, evidence, adminWeb.Origin, timeout.Token);
        try
        {
            await RunBrowserAsync(adminRoot, adminWeb.Origin, merchantWeb.Origin, email, evidence, proof,
                "playwright.catalogue-publication.config.ts", output, timeout.Token);
        }
        finally
        {
            File.Delete(proof);
        }

        Assert.Equal(coverage, await CoverageAsync(bootstrap));
        Assert.Equal(2L, await ScalarAsync(bootstrap, """
            SELECT count(*) FROM published_catalogue_offers
            WHERE development_fixture AND snapshot::jsonb ->> 'paymentConfirmationIsTaxInvoice' = 'false'
            """));
        Assert.Equal("1:3:1499000:5,2:2:1799000:7", await ScalarAsync(bootstrap, """
            SELECT string_agg(version_number || ':' || status || ':' || annual_price_paise || ':' || members_per_shop,
                ',' ORDER BY version_number)
            FROM plan_versions WHERE name = 'Fixture Growth'
            """));
        output.WriteLine($"Sanitized catalogue browser evidence: {evidence}");
    }

    internal static Dictionary<string, string?> Settings(BillingDelegationFixture signing)
    {
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        foreach (var (key, value) in signing.LicensingSettings())
        {
            settings[key] = value;
        }

        foreach (var (key, value) in CataloguePublicationTests.LocalSettings())
        {
            settings[key] = value;
        }

        return settings;
    }

    internal static async Task SeedShopAsync(LicensingPostgreSqlFixture database, LicensingSlotLease slot, Guid owner)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, slot).ConnectionString)
            .UseSnakeCaseNamingConvention().Options);
        var shop = Shop.Create("Catalogue Fixture Shop", "Fixture Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        db.Shops.Add(shop);
        db.ShopMemberships.Add(ShopMembership.Create(shop.Id, owner, ShopRole.Owner, true));
        await db.SaveChangesAsync();
    }

    internal static Task<object?> ScalarAsync(NpgsqlConnectionStringBuilder settings, string sql) =>
        LicensingPostgreSqlFixture.ReadScalarAsync(settings, sql);

    internal static Task<object?> CoverageAsync(NpgsqlConnectionStringBuilder settings) => ScalarAsync(settings, """
        SELECT json_build_array((SELECT json_agg(t ORDER BY term_id) FROM subscription_coverage_terms t),
            (SELECT json_agg(a ORDER BY request_id) FROM shop_affiliations a))::text
        """);

    internal static async Task<string> WriteBootstrapProofAsync(IServiceProvider services, string evidence, string origin,
        CancellationToken token)
    {
        await using var scope = services.CreateAsyncScope();
        var proof = await scope.ServiceProvider.GetRequiredService<PrepareBootstrapAdminOperation>()
            .PrepareAsync("admin-recovery-owner@example.test", "catalogue-publication-local-fixture", origin, true, token);
        Assert.False(proof.IsError);
        var path = Path.Combine(evidence, "proof");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var file = new FileStream(path, options);
        await using var writer = new StreamWriter(file);
        await writer.WriteAsync(proof.Value.Value.AsMemory(), token);
        return path;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    internal static async Task RunBrowserAsync(string root, string admin, string merchant, string email, string evidence,
        string proof, string config, ITestOutputHelper output, CancellationToken token)
#pragma warning restore IB1004
    {
        var start = new ProcessStartInfo("bun")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] { "x", "playwright", "test", "--config", "../../../tests/backend/licensing/browser/" + config })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["NODE_PATH"] = Path.Combine(root, "node_modules");
        start.Environment["ADMIN_RECOVERY_ADMIN_WEB"] = admin;
        start.Environment["ADMIN_RECOVERY_PROOF_FILE"] = proof;
        start.Environment["CATALOGUE_PUBLICATION_MERCHANT_WEB"] = merchant;
        start.Environment["CATALOGUE_PUBLICATION_MERCHANT_EMAIL"] = email;
        start.Environment["CATALOGUE_PUBLICATION_MERCHANT_PASSWORD"] = BillingDelegationTests.Password;
        start.Environment["CATALOGUE_PUBLICATION_EVIDENCE"] = evidence;

        await using var browser = new OwnedProcess(start);
        var stdout = browser.Process.StandardOutput.ReadToEndAsync(token);
        var stderr = browser.Process.StandardError.ReadToEndAsync(token);
        await browser.Process.WaitForExitAsync(token);
        var raw = Path.Combine(evidence, "browser");
        if (Directory.Exists(raw))
        {
            Directory.Delete(raw, recursive: true);
        }

        var report = await stdout;
        output.WriteLine(report);
        Assert.True(browser.Process.ExitCode == 0 && File.Exists(Path.Combine(evidence, "observations.json")),
            report + await stderr);
    }
}

internal sealed class CataloguePublicationBrowserFactAttribute : FactAttribute
{
    public CataloguePublicationBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("CATALOGUE_PUBLICATION_RUN_BROWSER") != "1")
        {
            Skip = "Set CATALOGUE_PUBLICATION_RUN_BROWSER=1 after building both shipping applications.";
        }
    }
}
