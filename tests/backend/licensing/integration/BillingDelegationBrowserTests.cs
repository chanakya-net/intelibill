using System.Diagnostics;
using System.Net;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class BillingDelegationBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [BillingDelegationBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MerchantOrigin_PreservesDelegationBoundary()
    {
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        await database.PrepareMerchantAsync(fixture.Slot!);
        var traffic = new InternalTraffic();
        await using var licensing = fixture.LicensingApi(configure: services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IStartupFilter>(traffic);
        });
        licensing.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var licensingClient = licensing.CreateClient();
        var licensingOrigin = licensingClient.BaseAddress!;
        await using var merchant = fixture.MerchantApi(licensingOrigin.AbsoluteUri);
        merchant.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var merchantClient = merchant.CreateClient();
        var actor = await BillingDelegationTests.SeedMerchantAsync(merchant.Services);
        var allowed = Guid.NewGuid();
        await fixture.GrantAsync(allowed, actor);

        var root = ProjectPaths.Root;
        var merchantRoot = Path.Combine(root, "src/frontend/intelibill");
        var adminRoot = Path.Combine(root, "src/frontend/licensing");
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var staging = new MerchantWebBuild(merchantRoot);
        await using var merchantWeb = await StartMerchantWebAsync(staging.Root, merchantClient.BaseAddress!, deadline.Token);
        await using var adminWeb = await StartAdminWebAsync(adminRoot, licensingOrigin, deadline.Token);
        var evidence = Directory.CreateTempSubdirectory("intelibill-billing-delegation-").FullName;
        await RunPlaywrightAsync(adminRoot, merchantWeb.Origin, adminWeb.Origin, licensingOrigin,
            allowed, evidence, deadline.Token);

        Assert.Equal(3, traffic.Requests);
        output.WriteLine("Licensing observed exactly two server delegations and one direct rejected request.");
        output.WriteLine($"Sanitized browser output directory {evidence}");
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private async Task RunPlaywrightAsync(string adminRoot, string merchantWeb, string adminWeb,
        Uri licensingOrigin, Guid account, string evidence, CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        var playwright = new ProcessStartInfo(
            "bun")
        { WorkingDirectory = adminRoot, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] {
            "x",
            "playwright",
            "test",
            "--config",
            "../../../tests/backend/licensing/browser/playwright.billing-delegation.config.ts" })
        {
            playwright.ArgumentList.Add(argument);
        }

        playwright.Environment["NODE_PATH"] = Path.Combine(adminRoot, "node_modules");
        playwright.Environment["BILLING_DELEGATION_MERCHANT_WEB"] = merchantWeb;
        playwright.Environment["BILLING_DELEGATION_ADMIN_WEB"] = adminWeb;
        playwright.Environment["BILLING_DELEGATION_LICENSING_API"] = licensingOrigin.AbsoluteUri;
        playwright.Environment["BILLING_DELEGATION_ACCOUNT"] = account.ToString("D");
        playwright.Environment["BILLING_DELEGATION_DENIED_ACCOUNT"] = Guid.NewGuid().ToString("D");
        playwright.Environment["BILLING_DELEGATION_EMAIL"] = BillingDelegationTests.Email;
        playwright.Environment["BILLING_DELEGATION_PASSWORD"] = BillingDelegationTests.Password;
        playwright.Environment["BILLING_DELEGATION_EVIDENCE"] = evidence;

        await using var run = new OwnedProcess(playwright);
        var stdout = run.Process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = run.Process.StandardError.ReadToEndAsync(cancellationToken);
        await run.Process.WaitForExitAsync(cancellationToken);
        var report = await stdout;
        output.WriteLine(report);
        var errors = await stderr;
        var browserArtifacts = Path.Combine(evidence, "browser");
        if (Directory.Exists(browserArtifacts))
        {
            Directory.Delete(browserArtifacts, recursive: true);
        }

        Assert.True(run.Process.ExitCode == 0 && File.Exists(Path.Combine(evidence, "observations.json")), errors);
    }
}

internal sealed class BillingDelegationBrowserFactAttribute : FactAttribute
{
    public BillingDelegationBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("BILLING_DELEGATION_RUN_BROWSER") != "1")
        {
            Skip = "Set BILLING_DELEGATION_RUN_BROWSER=1 after building both shipping web applications.";
        }
    }
}
