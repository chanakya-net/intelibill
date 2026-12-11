using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class OwnershipTransferBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [OwnershipTransferBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MerchantWeb_TransfersOwnershipWithoutChangingShopAuthority()
#pragma warning restore CA1506
    {
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        await database.PrepareMerchantAsync(fixture.Slot!);
        await using var licensing = BillingAccountsFixture.LicensingApi(fixture, clock: TimeProvider.System);
        licensing.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var licensingClient = licensing.CreateClient();
        await using var merchant = fixture.MerchantApi(licensingClient.BaseAddress!.AbsoluteUri);
        merchant.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var merchantClient = merchant.CreateClient();

        var ownerEmail = BillingAccountsFixture.UniqueEmail();
        var recipientEmail = BillingAccountsFixture.UniqueEmail();
        var strangerEmail = BillingAccountsFixture.UniqueEmail();
        var owner = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, ownerEmail);
        var recipient = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, recipientEmail);
        var stranger = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, strangerEmail);
        var ownerShop = await SeedShopAsync(fixture, owner, ShopRole.Owner);
        await SeedShopAsync(fixture, recipient, ShopRole.Staff);
        await SeedShopAsync(fixture, stranger, ShopRole.Owner);
        var shopRoles = await ShopAuthoritiesAsync(fixture);

        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var staging = new MerchantWebBuild(Path.Combine(ProjectPaths.Root, "src/frontend/intelibill"));
        await using var web = await StartMerchantWebAsync(staging.Root, merchantClient.BaseAddress!, deadline.Token);
        var evidence = Environment.GetEnvironmentVariable("OWNERSHIP_TRANSFER_EVIDENCE")
            ?? Directory.CreateTempSubdirectory("intelibill-ownership-transfer-browser-").FullName;
        Directory.CreateDirectory(evidence);
        var launch = new BrowserLaunch(web.Origin, licensingClient.BaseAddress, ownerEmail, recipientEmail, strangerEmail,
            ownerShop, evidence);
        await RunPlaywrightAsync(launch, deadline.Token);

        var rows = await BillingAccountsFixture.ReadAccountRowsAsync(database, fixture);
        Assert.Equal(2, rows.Length);
        Assert.Equal((owner, 2, 1), (rows[0].MerchantUserId, rows[0].Role, rows[0].Status));
        Assert.Equal((recipient, 1, 1), (rows[1].MerchantUserId, rows[1].Role, rows[1].Status));
        Assert.Equal(rows[0].AccountId, rows[1].AccountId);
        Assert.Equal(shopRoles, await ShopAuthoritiesAsync(fixture));
        Assert.Equal(1L, await BillingAccountsFixture.CountAsync(database, fixture, "SELECT count(*) FROM billing_ownership_acceptances"));
        output.WriteLine(
            "PostgreSQL confirmed one Owner, former Owner now Manager, one accepted transfer, and unchanged shop authority rows.");

        output.WriteLine($"Sanitized local fixture observations: {evidence}");
    }

    private static async Task RunPlaywrightAsync(BrowserLaunch launch, CancellationToken ct)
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
            "../../../tests/backend/licensing/browser/playwright.ownership-transfer.config.ts" })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["NODE_PATH"] = Path.Combine(adminRoot, "node_modules");
        start.Environment["OWNERSHIP_TRANSFER_WEB"] = launch.Web;
        start.Environment["OWNERSHIP_TRANSFER_LICENSING"] = launch.Licensing.AbsoluteUri;
        start.Environment["OWNERSHIP_TRANSFER_OWNER"] = launch.Owner;
        start.Environment["OWNERSHIP_TRANSFER_RECIPIENT"] = launch.Recipient;
        start.Environment["OWNERSHIP_TRANSFER_STRANGER"] = launch.Stranger;
        start.Environment["OWNERSHIP_TRANSFER_PASSWORD"] = BillingDelegationTests.Password;
        start.Environment["OWNERSHIP_TRANSFER_OWNER_SHOP"] = launch.OwnerShop.ToString("D");
        start.Environment["OWNERSHIP_TRANSFER_EVIDENCE"] = launch.Evidence;

        await using var run = new OwnedProcess(start);
        var stdout = run.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = run.Process.StandardError.ReadToEndAsync(ct);
        await run.Process.WaitForExitAsync(ct);
        var playwrightOutput = Path.Combine(launch.Evidence, "browser");
        if (Directory.Exists(playwrightOutput))
        {
            Directory.Delete(playwrightOutput, recursive: true);
        }

        var file = Path.Combine(launch.Evidence, "observations.json");
        Assert.True(run.Process.ExitCode == 0 && File.Exists(file), (await stdout) + (await stderr));
        using var evidence = JsonDocument.Parse(await File.ReadAllBytesAsync(file, ct));
        Assert.Equal(202, evidence.RootElement.GetProperty("issue").GetInt32());
        Assert.Equal(200, evidence.RootElement.GetProperty("accept").GetInt32());
        Assert.Equal(200, evidence.RootElement.GetProperty("recovered").GetInt32());
        Assert.Equal(404, evidence.RootElement.GetProperty("stranger").GetInt32());
    }

    private static async Task<Guid> SeedShopAsync(BillingDelegationFixture fixture, Guid actor, ShopRole role)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(fixture.MerchantBootstrap.ConnectionString)
            .UseSnakeCaseNamingConvention().Options);
        var shop = Shop.Create("Billing browser shop", "Fixture Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        db.Shops.Add(shop);
        db.ShopMemberships.Add(ShopMembership.Create(shop.Id, actor, role, isDefault: true));
        await db.SaveChangesAsync();
        return shop.Id;
    }

    private static async Task<string> ShopAuthoritiesAsync(BillingDelegationFixture fixture) =>
        (string)(await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.MerchantBootstrap, """
        SELECT string_agg(shop_id || ':' || user_id || ':' || role || ':' || status || ':' || authority_version, ',' ORDER BY id)
        FROM public.shop_memberships
        """))!;

    private sealed record BrowserLaunch(string Web, Uri Licensing, string Owner, string Recipient, string Stranger,
        Guid OwnerShop, string Evidence)
    {
        public override string ToString() => "[REDACTED]";
    }
}

internal sealed class OwnershipTransferBrowserFactAttribute : FactAttribute
{
    public OwnershipTransferBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("OWNERSHIP_TRANSFER_RUN_BROWSER") != "1")
        {
            Skip = "Set OWNERSHIP_TRANSFER_RUN_BROWSER=1 after building the shipping merchant web application.";
        }
    }
}
