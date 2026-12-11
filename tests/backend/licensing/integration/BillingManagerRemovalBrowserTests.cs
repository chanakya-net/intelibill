using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class BillingManagerRemovalBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [BillingManagerRemovalBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MerchantWeb_RemovesManagerAndClearsRevokedAccountViews()
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var fixture = await BillingDelegationFixture.CreateAsync(database);
#pragma warning restore CA2000
        await database.PrepareMerchantAsync(fixture.Slot!);
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var licensing = BillingAccountsFixture.LicensingApi(fixture, clock: TimeProvider.System);
#pragma warning restore CA2000
        licensing.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var licensingClient = licensing.CreateClient();
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
        var merchant = fixture.MerchantApi(licensingClient.BaseAddress!.AbsoluteUri);
#pragma warning restore CA2000
        merchant.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var merchantClient = merchant.CreateClient();
        await using var scenario = new BillingManagerRemovalTests.Scenario(database, fixture, licensing, merchant, fixture.Slot!);
        await scenario.ArrangeAsync();
        var otherAccount = await BillingManagerRemovalTests.CreateAsync(scenario.Manager);

        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var staging = new MerchantWebBuild(Path.Combine(ProjectPaths.Root, "src/frontend/intelibill"));
        await using var web = await StartMerchantWebAsync(staging.Root, merchantClient.BaseAddress!, deadline.Token);
        var evidence = Directory.CreateTempSubdirectory("intelibill-billing-manager-removal-browser-").FullName;
        await RunPlaywrightAsync(new Dictionary<string, string?>
        {
            ["WEB"] = web.Origin,
            ["LICENSING"] = licensingClient.BaseAddress.AbsoluteUri,
            ["OWNER"] = scenario.OwnerEmail,
            ["MANAGER"] = scenario.ManagerEmail,
            ["PASSWORD"] = BillingDelegationTests.Password,
            ["ACCOUNT"] = scenario.Account.ToString("D"),
            ["MEMBER"] = scenario.Member.ToString("D"),
            ["SHOP"] = scenario.Shop.ToString("D"),
            ["OTHER"] = otherAccount.ToString("D"),
            ["EVIDENCE"] = evidence,
        }, deadline.Token);

        Assert.Equal(1L, await scenario.CountAsync("SELECT count(*) FROM billing_member_removals WHERE after_revision = 2"));
        Assert.Equal(1L, await scenario.CountAsync(
            $"SELECT count(*) FROM billing_account_members WHERE account_id = '{scenario.Account:D}' AND role = 1 AND status = 1"));
        Assert.Equal(scenario.ShopAuthorities, await BillingManagerRemovalTests.ShopAuthoritiesAsync(database, scenario.Slot));
        output.WriteLine("Sanitized local fixture observations: " + evidence);
        output.WriteLine(await File.ReadAllTextAsync(Path.Combine(evidence, "observations.json"), deadline.Token));
    }

    private static async Task RunPlaywrightAsync(Dictionary<string, string?> settings, CancellationToken ct)
    {
        var adminRoot = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");
        var start = new ProcessStartInfo("bun")
        {
            WorkingDirectory = adminRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] {
            "x",
            "playwright",
            "test",
            "--config",
            "../../../tests/backend/licensing/browser/playwright.billing-manager-removal.config.ts" })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["NODE_PATH"] = Path.Combine(adminRoot, "node_modules");
        foreach (var (name, value) in settings)
        {
            start.Environment["BillingInvitationB_" + name] = value;
        }

        await using var run = new OwnedProcess(start);
        var stdout = run.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = run.Process.StandardError.ReadToEndAsync(ct);
        await run.Process.WaitForExitAsync(ct);
        var evidence = settings["EVIDENCE"]!;
        var playwrightOutput = Path.Combine(evidence, "browser");
        if (Directory.Exists(playwrightOutput))
        {
            Directory.Delete(playwrightOutput, recursive: true);
        }

        var file = Path.Combine(evidence, "observations.json");
        var diagnostics = CredentialLine().Replace((await stdout) + (await stderr), "[fixture credential redacted]");
        Assert.True(run.Process.ExitCode == 0 && File.Exists(file), diagnostics);
        using var observations = JsonDocument.Parse(await File.ReadAllBytesAsync(file, ct));
        Assert.Equal(0, observations.RootElement.GetProperty("cancelRequests").GetInt32());
        Assert.Equal(200, observations.RootElement.GetProperty("replay").GetInt32());
        Assert.Equal(403, observations.RootElement.GetProperty("affiliationDenied").GetInt32());
        Assert.Equal(403, observations.RootElement.GetProperty("rosterDenied").GetInt32());
    }

    [GeneratedRegex("(?im)^.*authorization:.*$")]
    private static partial Regex CredentialLine();

    private sealed class BillingManagerRemovalBrowserFactAttribute : FactAttribute
    {
        public BillingManagerRemovalBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
        {
            if (Environment.GetEnvironmentVariable("BillingInvitationB_RUN_BROWSER") != "1")
            {
                Skip = "Set BillingInvitationB_RUN_BROWSER=1 after building the shipping merchant web application.";
            }
        }
    }
}
