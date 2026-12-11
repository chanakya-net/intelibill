using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class PaymentConfirmationBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [PaymentConfirmationBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MemberDownloadsImmutableConfirmationAndBillingOperatorReadsIdenticalBytes()
    {
        var evidence = Environment.GetEnvironmentVariable("PAYMENT_CONFIRMATION_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence));
        Directory.CreateDirectory(evidence);
        var scratch = Directory.CreateTempSubdirectory("intelibill-payment-confirmation-");
        try
        { await RunAsync(evidence, scratch.FullName); }
        finally { scratch.Delete(recursive: true); }
    }

    private async Task RunAsync(string evidence, string scratch)
    {
        await using var fixture = await SimulatorPurchaseFixture.StartAsync(database, new() { Now = WholeSecondStart }, browser: true);
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        var other = await AccessStatusFixture.CreateAccountAsync(purchase.Payer.Client);
        var seed = await ManualPaymentTests.EnrollBillingAsync(fixture, ManualPaymentTests.BillingEmail);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        var ct = deadline.Token;
        var merchantRoot = Path.Combine(ProjectPaths.Root, "src/frontend/intelibill");
        var adminRoot = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");
        using var staged = new MerchantWebBuild(merchantRoot);
        await using var merchantApi = await ProviderSwitchApiRelay.StartAsync(purchase.Payer.Client.BaseAddress!, ct);
        await using var adminApi = await ProviderSwitchApiRelay.StartAsync(fixture.Delivery.LicensingApi.BaseAddress!, ct);
        await using var merchant = await StartMerchantWebAsync(staged.Root, merchantApi.Origin, ct);
        await using var admin = await StartAdminWebAsync(adminRoot, adminApi.Origin, ct);
        await SecretsAsync(scratch, fixture, purchase, seed, ct);
        var start = BrowserStart(adminRoot, admin.Origin, merchant.Origin, scratch, evidence, purchase, other);
        await using var browser = new OwnedProcess(start);
        var stdout = browser.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = browser.Process.StandardError.ReadToEndAsync(ct);
        await MutateAfterDownloadAsync(browser.Process, fixture, purchase, scratch, admin.Origin, ct);
        await browser.Process.WaitForExitAsync(ct);
        var report = await stdout + await stderr;
        output.WriteLine(report);
        await File.WriteAllTextAsync(Path.Combine(evidence, "playwright.log"), report + $"\nexit={browser.Process.ExitCode}\n", ct);
        Assert.True(browser.Process.ExitCode == 0 && report.Contains("1 passed", StringComparison.Ordinal), report);
        await RecordAsync(fixture, purchase, evidence, adminRoot, merchantRoot, ct);
    }

    private static async Task MutateAfterDownloadAsync(
        Process process,
        SimulatorPurchaseFixture fixture,
        Purchase purchase,
        string scratch,
        string adminOrigin,
        CancellationToken ct)
    {
        while (!process.HasExited && !File.Exists(Path.Combine(scratch, "downloaded")))
        {
            await Task.Delay(50, ct);
        }

        if (process.HasExited)
        {
            return;
        }

        await PaymentConfirmationTests.MutateAsync(fixture, purchase);
        await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(fixture, adminOrigin, ct);
        await File.WriteAllTextAsync(
            Path.Combine(scratch, "mutated"),
            fixture.Hosts.Fixture.Clock.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
            ct);
    }

    private static async Task SecretsAsync(
        string scratch,
        SimulatorPurchaseFixture fixture,
        Purchase purchase,
        string seed,
        CancellationToken ct)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var file = new FileStream(Path.Combine(scratch, "sessions.json"), options);
        await JsonSerializer.SerializeAsync(file, new
        {
            admin = ManualPaymentTests.BillingEmail,
            adminPassword = AuditHistoryTests.InviteePassword,
            seed,
            merchant = purchase.Payer.Email,
            merchantPassword = BillingDelegationTests.Password,
            adminTime = fixture.Hosts.Fixture.Clock.GetUtcNow().ToUnixTimeSeconds(),
        }, cancellationToken: ct);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static ProcessStartInfo BrowserStart(
        string root,
        string admin,
        string merchant,
        string scratch,
        string evidence,
        Purchase purchase,
        Guid other)
#pragma warning restore IB1004
    {
        var start = new ProcessStartInfo("bun") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] {
            "x",
            "playwright",
            "test",
            "--config",
            "../../../tests/backend/licensing/browser/playwright.payment-confirmation.config.ts" })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["ADMIN_WEB"] = admin,
            ["MERCHANT_WEB"] = merchant,
            ["TEMPORARY"] = scratch,
            ["EVIDENCE_DIR"] = evidence,
            ["ACCOUNT"] = purchase.Account.ToString("D"),
            ["ORDER"] = purchase.Quote.OrderId.ToString("D"),
            ["OTHER_ACCOUNT"] = other.ToString("D")
        })
        {
            start.Environment["PaymentConfirmation_" + key] = value;
        }

        start.Environment["NODE_PATH"] = Path.Combine(root, "node_modules");
        return start;
    }

    private static async Task RecordAsync(
        SimulatorPurchaseFixture fixture,
        Purchase purchase,
        string evidence,
        string admin,
        string merchant,
        CancellationToken ct)
    {
        Assert.Equal(1L, await fixture.CountAsync("payment_confirmations"));
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments"));
        AssertStatus(await StatusAsync(purchase.Payer.Client, purchase.Quote), "Verified", "Fulfilled", "Applied");
        var row = Assert.Single(
            (await purchase.Payer.Client.GetFromJsonAsync<PaymentConfirmationV1[]>(PaymentPath(purchase.Quote) + "/confirmations", ct))!);
        var bytes = await purchase.Payer.Client.GetByteArrayAsync(
            PaymentPath(purchase.Quote) + $"/confirmations/{row.ConfirmationId}/document",
            ct);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(evidence, "merchant-original.txt"), ct));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(evidence, "merchant-after-edits.txt"), ct));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(evidence, "admin-identical.txt"), ct));
        await File.WriteAllTextAsync(Path.Combine(evidence, "browser-postgres.json"), JsonSerializer.Serialize(new
        {
            confirmations = 1,
            verified = 1,
            fulfilments = 1,
            access = "Applied",
            identicalDownloads = 3,
            documentSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            adminIndexSha = Convert.ToHexStringLower(
                SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(admin, "dist/ADMIN/browser/index.html"), ct))),
            merchantManifestSha = Convert.ToHexStringLower(
                SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(merchant, "dist/INVENTORY/browser/ngsw.json"), ct))),
            boundary =
                "Current merchant/admin builds, real APIs and PostgreSQL; development simulator receipt fixture " +
                "only. No live provider verification."
        }), ct);
    }
}

internal sealed class PaymentConfirmationBrowserFactAttribute : FactAttribute
{
    public PaymentConfirmationBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("PAYMENT_CONFIRMATION_RUN_BROWSER") != "1")
        {
            Skip = "Set PAYMENT_CONFIRMATION_RUN_BROWSER=1 after building both current apps.";
        }
    }
}
