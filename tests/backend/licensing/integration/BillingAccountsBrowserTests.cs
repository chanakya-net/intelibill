using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Local fixture verification: real Chromium against the built merchant web, both APIs on loopback with
/// the production membership adapter, and disposable PostgreSQL. It shows no live provider or key vault.
/// </summary>
public sealed class BillingAccountsBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [BillingAccountsBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MerchantWeb_CreatesAndListsBillingAccounts()
#pragma warning restore CA1506
    {
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        await database.PrepareMerchantAsync(fixture.Slot!);
        var traffic = new InternalTraffic();
        await using var licensing = BillingAccountsFixture.LicensingApi(fixture, clock: TimeProvider.System,
            configure: services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(traffic));
        licensing.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var licensingClient = licensing.CreateClient();
        var licensingOrigin = licensingClient.BaseAddress!;
        await using var merchant = fixture.MerchantApi(licensingOrigin.AbsoluteUri);
        merchant.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var merchantClient = merchant.CreateClient();

        var emailA = BillingAccountsFixture.UniqueEmail();
        var emailB = BillingAccountsFixture.UniqueEmail();
        var emailC = BillingAccountsFixture.UniqueEmail();
        var actorA = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, emailA);
        var actorB = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, emailB);
        var actorC = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, emailC);
        await SeedShopAsync(fixture, actorC);
        await BillingPaginationFixture.SeedAsync(database, fixture, actorC, 100);
        await SeedShopAsync(fixture, actorA);
        var shopB = await SeedShopAsync(fixture, actorB);
        var memberships = await CountMerchantAsync(fixture, "SELECT count(*) FROM shop_memberships");

        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var staging = new MerchantWebBuild(Path.Combine(ProjectPaths.Root, "src/frontend/intelibill"));
        await using var merchantWeb = await StartMerchantWebAsync(staging.Root, merchantClient.BaseAddress!, deadline.Token);
        var evidence = Directory.CreateTempSubdirectory("intelibill-billing-accounts-").FullName;
        var observations = await RunPlaywrightAsync(merchantWeb.Origin, licensingOrigin, emailA, emailB, emailC, shopB,
            evidence, deadline.Token);

        var rows = await BillingAccountsFixture.ReadAccountRowsAsync(database, fixture);
        Assert.Equal(105, rows.Length);
        var pageRows = rows.Where(row => row.MerchantUserId == actorC).ToArray();
        Assert.Equal(101, pageRows.Length);
        Assert.All(pageRows, row => Assert.Equal((1, 1), (row.Role, row.Status)));
        Assert.Contains(pageRows, row => row.AccountId == observations.GetProperty("createdPastFirstPage").GetGuid());
        rows = rows.Where(row => row.MerchantUserId != actorC).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.All(rows, row => Assert.Equal((actorA, 1, 1), (row.MerchantUserId, row.Role, row.Status)));
        Assert.Equal(
            observations.GetProperty("accountIds").EnumerateArray().Select(id => id.GetGuid()).Order(),
            rows.Select(row => row.AccountId).Order());
        Assert.DoesNotContain(rows, row => row.MerchantUserId == actorB);
        Assert.Equal(memberships, await CountMerchantAsync(fixture, "SELECT count(*) FROM shop_memberships"));
        // A background refresh may be cancelled during navigation before it reaches the licensing relay.
        var minimum = observations.GetProperty("accountResponsesReceived").GetInt32() +
            observations.GetProperty("deliberatelyLostResponses").GetInt32();
        Assert.InRange(traffic.AccountRequests, minimum, observations.GetProperty("accountRequestsStarted").GetInt32());
        Assert.True(traffic.Observations > 0);
        output.WriteLine(
            $"Local fixture verification: {traffic.AccountRequests} delegated licensing requests; four accounts " +
            $"owned by A; 101 by C, including a creation beyond page one retained after reload.");
        output.WriteLine($"Sanitized browser output directory {evidence}");
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private async Task<JsonElement> RunPlaywrightAsync(string merchantWeb, Uri licensingOrigin, string emailA,
        string emailB, string emailC, Guid shopB, string evidence, CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        var adminRoot = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");
        var playwright = new ProcessStartInfo(
            "bun")
        { WorkingDirectory = adminRoot, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] {
            "x",
            "playwright",
            "test",
            "--config",
            "../../../tests/backend/licensing/browser/playwright.billing-accounts.config.ts" })
        {
            playwright.ArgumentList.Add(argument);
        }

        playwright.Environment["NODE_PATH"] = Path.Combine(adminRoot, "node_modules");
        playwright.Environment["BILLING_ACCOUNTS_MERCHANT_WEB"] = merchantWeb;
        playwright.Environment["BILLING_ACCOUNTS_LICENSING_API"] = licensingOrigin.AbsoluteUri;
        playwright.Environment["BILLING_ACCOUNTS_EMAIL_A"] = emailA;
        playwright.Environment["BILLING_ACCOUNTS_EMAIL_B"] = emailB;
        playwright.Environment["BILLING_ACCOUNTS_EMAIL_C"] = emailC;
        playwright.Environment["BILLING_ACCOUNTS_PASSWORD"] = BillingDelegationTests.Password;
        playwright.Environment["BILLING_ACCOUNTS_SHOP_B"] = shopB.ToString("D");
        playwright.Environment["BILLING_ACCOUNTS_MENU_LABEL"] = "Billing accounts";
        playwright.Environment["BILLING_ACCOUNTS_EVIDENCE"] = evidence;

        await using var run = new OwnedProcess(playwright);
        var stdout = run.Process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = run.Process.StandardError.ReadToEndAsync(cancellationToken);
        await run.Process.WaitForExitAsync(cancellationToken);
        output.WriteLine(await stdout);
        var errors = await stderr;
        var browserArtifacts = Path.Combine(evidence, "browser");
        if (Directory.Exists(browserArtifacts))
        {
            Directory.Delete(browserArtifacts, recursive: true);
        }

        var file = Path.Combine(evidence, "observations.json");
        Assert.True(run.Process.ExitCode == 0 && File.Exists(file), errors);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }

        var text = await File.ReadAllTextAsync(file, cancellationToken);
        Assert.DoesNotContain("Bearer", text, StringComparison.Ordinal);
        Assert.DoesNotContain(BillingDelegationTests.Password, text, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<Guid> SeedShopAsync(BillingDelegationFixture fixture, Guid actor)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(fixture.MerchantBootstrap.ConnectionString)
            .UseSnakeCaseNamingConvention().Options);
        var shop = Shop.Create("Billing browser shop", "Fixture Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        db.Shops.Add(shop);
        db.ShopMemberships.Add(ShopMembership.Create(shop.Id, actor, ShopRole.Owner, isDefault: true));
        await db.SaveChangesAsync();
        return shop.Id;
    }

    private static async Task<long> CountMerchantAsync(BillingDelegationFixture fixture, string sql) =>
        (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.MerchantBootstrap, sql))!;
}

internal sealed class BillingAccountsBrowserFactAttribute : FactAttribute
{
    public BillingAccountsBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("BILLING_ACCOUNTS_RUN_BROWSER") != "1")
        {
            Skip = "Set BILLING_ACCOUNTS_RUN_BROWSER=1 after building the shipping merchant web application.";
        }
    }
}
