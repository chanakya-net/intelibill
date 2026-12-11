using System.Diagnostics;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class PaidCapacityIncreaseBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Configuration = "../../../tests/backend/licensing/browser/playwright.paid-capacity-increase.config.ts";

    [PaidCapacityIncreaseBrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Browser")]
    public async Task OwnerRecoversPaidIncreaseInChromium(bool review)
    {
        var evidence = Environment.GetEnvironmentVariable("PAID_CAPACITY_INCREASE_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence), "Set PAID_CAPACITY_INCREASE_EVIDENCE_DIR.");
        evidence = Path.Combine(evidence, review ? "review" : "applied", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidence);
        await using var fixture = await StartAsync(database, CapacityIncreaseQuoteTests.January31, browser: true);
        var package = await fixture.PackageAsync(2, CapacityIncreaseQuoteTests.ShopNames);
        var (originalOrder, term) = await PurchaseAsync(package, "Month");
        await fixture.Checkout.Delivery.DrainAsync(source: true);
        await fixture.Checkout.Delivery.DrainAsync(source: false);
        var successor = await CapacityIncreaseQuoteTests.RepriceAsync(fixture, package, 18000L);
        var original = await SubscriptionRenewalTests.TermRowAsync(fixture, term);
        fixture.At(CapacityIncreaseQuoteTests.February14);

        await fixture.Checkout.Delivery.ScanAsync(true);
        await fixture.Checkout.Delivery.DrainAsync(true);
        await fixture.Checkout.Delivery.DrainAsync(false);
        var frontend = Path.Combine(ProjectPaths.Root, "src/frontend/intelibill");
        using var staged = new MerchantWebBuild(frontend);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using var web = await StartMerchantWebAsync(staged.Root, package.Payer.Client.BaseAddress!, timeout.Token);
        var run = new Run(frontend, evidence, package.Payer.Email, package.Account, term, successor);
        await RunAsync(run, web.Origin, fixture, review, timeout.Token);
        Assert.Equal(original, await SubscriptionRenewalTests.TermRowAsync(fixture, term));
        var order = Guid.Parse(await File.ReadAllTextAsync(Path.Combine(evidence, "captured.txt"), timeout.Token));
        var filter = $"order_id='{order:D}'";
        Assert.Equal(1L, await fixture.CountAsync("payment_attempts", filter));
        Assert.Equal(1L, await fixture.CountAsync("verified_payments", filter));
        Assert.Equal(1L, await fixture.CountAsync("payment_confirmations", filter));
        Assert.Equal(1L, await fixture.CountAsync("subscription_coverage_terms"));
        var actual = await CapacityIncreaseQuoteTests.AccountTermAsync(package, term);
        Assert.Equal(review ? 3 : 4, actual.GetProperty("purchasedCapacity").GetInt32());
        Assert.Equal(CapacityIncreaseQuoteTests.February29, actual.GetProperty("paidThrough").GetDateTimeOffset());
        await RecordEvidenceAsync(run, originalOrder, order, actual, review, timeout.Token);
        output.WriteLine(
            $"Verified one payment, attempt and confirmation. Capacity {actual.GetProperty("purchasedCapacity")}. " +
            $"Original deadline {CapacityIncreaseQuoteTests.February29:O}. Evidence {evidence}");
    }

    private static async Task RecordEvidenceAsync(Run run, CheckoutQuoteV1 original, Guid order, JsonElement term,
        bool review, CancellationToken ct)
    {
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(run.Frontend, "dist/INVENTORY/browser/ngsw.json"), ct));
        var git = new ProcessStartInfo("git") { WorkingDirectory = ProjectPaths.Root, RedirectStandardOutput = true };
        git.ArgumentList.Add("rev-parse");
        git.ArgumentList.Add("HEAD");
        await using var process = new OwnedProcess(git);
        var sha = (await process.Process.StandardOutput.ReadToEndAsync(ct)).Trim();
        await process.Process.WaitForExitAsync(ct);
        Assert.Equal(0, process.Process.ExitCode);
        var result = new
        {
            sha,
            buildId = manifest.RootElement.GetProperty("appData").GetProperty("buildId").GetString(),
            originalOrder = original.OrderId,
            original.AnchorLocal,
            original.PreviewEndsAt,
            termId = run.Term,
            paidThrough = term.GetProperty("paidThrough").GetDateTimeOffset(),
            capacity = term.GetProperty("purchasedCapacity").GetInt32(),
            increaseOrder = order,
            amountPaise = 10862,
            simulatorVerifiedPayments = 1,
            attempts = 1,
            confirmations = 1,
            terms = 1,
            disposition = review ? "PaidNeedsReview" : "Applied",
            browser = "Chromium",
            screenshot = "paid-capacity.png",
            passed = 1,
            skipped = 0,
        };
        await File.WriteAllTextAsync(Path.Combine(run.Evidence, "build-and-postgres.json"), JsonSerializer.Serialize(result), ct);
    }

    private async Task RunAsync(Run run, string origin, SubscriptionRenewalFixture fixture, bool review, CancellationToken ct)
    {
        var start = new ProcessStartInfo(
            "bun")
        { WorkingDirectory = run.Frontend, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "x", "playwright", "test", "--config", Configuration })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["PAID_CAPACITY_INCREASE_OUTCOME"] = review ? "review" : "applied";
        start.Environment["NODE_PATH"] = Path.Combine(run.Frontend, "node_modules");
        start.Environment["PAID_CAPACITY_INCREASE_MERCHANT_WEB"] = origin;
        start.Environment["PAID_CAPACITY_INCREASE_OWNER"] = run.Owner;
        start.Environment["PAID_CAPACITY_INCREASE_PASSWORD"] = BillingDelegationTests.Password;
        start.Environment["PAID_CAPACITY_INCREASE_EVIDENCE_DIR"] = run.Evidence;
        start.Environment["PAID_CAPACITY_INCREASE_ACCOUNT"] = run.Account.ToString("D");
        start.Environment["PAID_CAPACITY_INCREASE_TERM"] = run.Term.ToString("D");
        start.Environment["PAID_CAPACITY_INCREASE_TARGET"] = run.Target.ToString("D");
        start.Environment["PAID_CAPACITY_INCREASE_AMOUNT"] = CapacityIncreaseQuoteTests.Rupees(10862L);
        await using var browser = new OwnedProcess(start);
        var stdout = browser.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = browser.Process.StandardError.ReadToEndAsync(ct);
        while (!File.Exists(Path.Combine(run.Evidence, "captured.txt")) && !browser.Process.HasExited)
        {
            await Task.Delay(100, ct);
        }

        if (!browser.Process.HasExited)
        {
            await fixture.Checkout.Delivery.DrainAsync(true);
            await fixture.Checkout.Delivery.DrainAsync(false);
            if (review)
            {
                fixture.At(CapacityIncreaseQuoteTests.February14.AddMinutes(5));
            }

            await fixture.Checkout.Delivery.DrainAsync(true);
            await fixture.Checkout.Delivery.DrainAsync(false);
        }
        await browser.Process.WaitForExitAsync(ct);
        var report = await stdout;
        output.WriteLine(report);
        var raw = Path.Combine(run.Evidence, "playwright");
        if (Directory.Exists(raw))
        {
            Directory.Delete(raw, recursive: true);
        }

        await File.WriteAllTextAsync(Path.Combine(run.Evidence, "paid-capacity-playwright.log"), report, ct);
        Assert.True(browser.Process.ExitCode == 0 && report.Contains("1 passed", StringComparison.Ordinal)
            && !report.Contains("skipped", StringComparison.OrdinalIgnoreCase), report + await stderr);
    }

    private sealed record Run(string Frontend, string Evidence, string Owner, Guid Account, Guid Term, Guid Target);
}

internal sealed class PaidCapacityIncreaseBrowserTheoryAttribute : TheoryAttribute
{
    public PaidCapacityIncreaseBrowserTheoryAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("PAID_CAPACITY_INCREASE_RUN_BROWSER") != "1")
        {
            Skip = "Set PAID_CAPACITY_INCREASE_RUN_BROWSER=1 after building the shipping merchant application.";
        }
    }
}
