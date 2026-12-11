using System.Diagnostics;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Shipping merchant web build in Chromium against real merchant and licensing APIs (loopback Kestrel), each on its
/// own PostgreSQL database. A three-slot monthly package bought on 31 January 2028 (leap year) is quoted for a fourth
/// slot on 14 February after a catalogue reprice. Simulator purchase evidence only: no real provider is contacted.
/// </summary>
public sealed class CapacityIncreaseQuoteBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Configuration = "../../../tests/backend/licensing/browser/playwright.capacity-increase-quote.config.ts";

    [CapacityIncreaseQuoteBrowserFact]
    [Trait("Category", "Browser")]
    public async Task OwnerReviewsCapacityIncreaseInChromium()
    {
        var evidence = Environment.GetEnvironmentVariable("CAPACITY_INCREASE_QUOTE_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence), "Set CAPACITY_INCREASE_QUOTE_EVIDENCE_DIR.");
        Directory.CreateDirectory(evidence);
        await using var fixture = await StartAsync(database, CapacityIncreaseQuoteTests.January31, browser: true);
        var package = await fixture.PackageAsync(2, CapacityIncreaseQuoteTests.ShopNames);
        var (_, term) = await PurchaseAsync(package, "Month");
        await fixture.Checkout.Delivery.DrainAsync(source: true);
        await fixture.Checkout.Delivery.DrainAsync(source: false);
        var successor = await CapacityIncreaseQuoteTests.RepriceAsync(fixture, package, 18000L);
        var before = await CapacityIncreaseQuoteTests.EvidenceAsync(fixture, term);
        fixture.At(CapacityIncreaseQuoteTests.February14);

        var frontend = Path.Combine(ProjectPaths.Root, "src/frontend/intelibill");
        using var staged = new MerchantWebBuild(frontend);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using var web = await StartMerchantWebAsync(staged.Root, package.Payer.Client.BaseAddress!, timeout.Token);
        var run = new Run(frontend, evidence, package.Payer.Email, package.Account, term, successor);
        await RunAsync(run, web.Origin, timeout.Token);

        Assert.Equal(before, await CapacityIncreaseQuoteTests.EvidenceAsync(fixture, term));
        Assert.Equal(1L, await fixture.CountAsync("capacity_change_quotes"));
        await RecordAsync(fixture, run, before, timeout.Token);
    }

    private async Task RunAsync(Run run, string origin, CancellationToken ct)
    {
        var start = new ProcessStartInfo(
            "bun")
        { WorkingDirectory = run.Frontend, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "x", "playwright", "test", "--config", Configuration, "--grep", "@quote" })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["NODE_PATH"] = Path.Combine(run.Frontend, "node_modules");
        start.Environment["CAPACITY_INCREASE_QUOTE_MERCHANT_WEB"] = origin;
        start.Environment["CAPACITY_INCREASE_QUOTE_OWNER"] = run.Owner;
        start.Environment["CAPACITY_INCREASE_QUOTE_PASSWORD"] = BillingDelegationTests.Password;
        start.Environment["CAPACITY_INCREASE_QUOTE_EVIDENCE_DIR"] = run.Evidence;
        start.Environment["CAPACITY_INCREASE_QUOTE_ACCOUNT"] = run.Account.ToString("D");
        start.Environment["CAPACITY_INCREASE_QUOTE_TERM"] = run.Term.ToString("D");
        start.Environment["CAPACITY_INCREASE_QUOTE_TARGET"] = run.Target.ToString("D");
        start.Environment["CAPACITY_INCREASE_QUOTE_AMOUNT"] = CapacityIncreaseQuoteTests.Rupees(10862L);
        await using var browser = new OwnedProcess(start);
        var stdout = browser.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = browser.Process.StandardError.ReadToEndAsync(ct);
        await browser.Process.WaitForExitAsync(ct);
        var report = await stdout;
        output.WriteLine(report);
        var raw = Path.Combine(run.Evidence, "playwright");
        if (Directory.Exists(raw))
        {
            Directory.Delete(raw, recursive: true);
        }

        await File.WriteAllTextAsync(Path.Combine(run.Evidence, "quote-playwright.log"), report, ct);
        Assert.True(browser.Process.ExitCode == 0 && report.Contains("1 passed", StringComparison.Ordinal)
            && !report.Contains("skipped", StringComparison.OrdinalIgnoreCase), report + await stderr);
    }

    private static async Task RecordAsync(SubscriptionRenewalFixture fixture, Run run, string before, CancellationToken ct)
    {
        using var ngsw = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(run.Frontend, "dist/INVENTORY/browser/ngsw.json"), ct));
        var git = new ProcessStartInfo("git") { WorkingDirectory = ProjectPaths.Root, RedirectStandardOutput = true };
        git.ArgumentList.Add("rev-parse");
        git.ArgumentList.Add("HEAD");
        await using var process = new OwnedProcess(git);
        var sha = (await process.Process.StandardOutput.ReadToEndAsync(ct)).Trim();
        await process.Process.WaitForExitAsync(ct);
        var quote = (await File.ReadAllTextAsync(Path.Combine(run.Evidence, "quote.txt"), ct)).Trim();
        await File.WriteAllTextAsync(Path.Combine(run.Evidence, "build-and-postgres.json"), JsonSerializer.Serialize(new
        {
            sha,
            buildId = ngsw.RootElement.GetProperty("appData").GetProperty("buildId").GetString(),
            quote,
            term = run.Term,
            termAndPaymentEvidenceBefore = before,
            termAndPaymentEvidenceAfter = await CapacityIncreaseQuoteTests.EvidenceAsync(fixture, run.Term),
            storedQuote = await fixture.ScalarAsync($"""
                SELECT outcome || ' amount=' || amount_paise || ' purchased=' || purchased_gross_paise || ' target=' ||
                    target_gross_paise || ' seconds=' || remaining_seconds || '/' || total_seconds || ' shops=' || shop_count ||
                    ' provider=' || provider_id || ' routing=' || routing_revision
                FROM capacity_change_quotes WHERE quote_id = '{quote}'
                """),
            capacityQuotes = await fixture.CountAsync("capacity_change_quotes"),
            checkoutOrders = await fixture.CountAsync("checkout_orders"),
            paymentAttempts = await fixture.CountAsync("payment_attempts"),
            verifiedPayments = await fixture.CountAsync("verified_payments"),
            fulfilments = await fixture.CountAsync("payment_fulfilments"),
            command = "bun x playwright test --config " + Configuration + " --grep @quote",
            passed = 1,
            skipped = 0,
            boundary = "Development simulator purchase and local catalogue fixtures only; no real payment provider was contacted.",
        }), ct);
    }

    private sealed record Run(string Frontend, string Evidence, string Owner, Guid Account, Guid Term, Guid Target);
}

internal sealed class CapacityIncreaseQuoteBrowserFactAttribute : FactAttribute
{
    public CapacityIncreaseQuoteBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("CAPACITY_INCREASE_QUOTE_RUN_BROWSER") != "1")
        {
            Skip = "Set CAPACITY_INCREASE_QUOTE_RUN_BROWSER=1 after building the shipping merchant application.";
        }
    }
}
