using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// Dual-host shipping admin + merchant web builds in Chromium against real APIs and real PostgreSQL.
/// Development simulator payment and local fixtures support notice scheduling and visibility only;
/// no live email delivery or payment provider verification is claimed.
/// </summary>
public sealed partial class LicenceNoticePlanningBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
#pragma warning restore CA1506
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Config = "../../../tests/backend/licensing/browser/playwright.licence-notice-planning.config.ts";
    private const string BillingAdminEmail = "licence-notice-planning.browser.billing@example.test";
    private const string SupportAdminEmail = "licence-notice-planning.browser.support@example.test";
    private const string SecurityAdminEmail = "licence-notice-planning.browser.security@example.test";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [LicenceNoticePlanningBrowserFact]
    [Trait("Category", "Browser")]
    public Task MerchantNoticesFollowLiveShopAndBillingAuthority() =>
        RunBrowserCaseAsync("MerchantNoticesFollowLiveShopAndBillingAuthority", "merchant");

    [LicenceNoticePlanningBrowserFact]
    [Trait("Category", "Browser")]
    public Task ProviderPreviewUsesLiveCapabilityAndShowsScheduledState() =>
        RunBrowserCaseAsync("ProviderPreviewUsesLiveCapabilityAndShowsScheduledState", "provider");

    private async Task RunBrowserCaseAsync(string grep, string label)
    {
        var evidence = Environment.GetEnvironmentVariable("LICENCE_NOTICE_PLANNING_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence), "Set LICENCE_NOTICE_PLANNING_EVIDENCE_DIR.");
        Directory.CreateDirectory(evidence);

        var scratch = Directory.CreateTempSubdirectory($"intelibill-licence-notice-planning-{label}-");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        try
        {
            await RunAsync(grep, label, evidence, scratch.FullName, limit.Token);
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private async Task RunAsync(string grep, string label, string evidence, string scratch, CancellationToken ct)
    {
        var jan31 = Utc("2028-01-31T04:30:00Z");
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            jan31,
            settings: new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
            {
                ["Database:MaxPoolSize"] = "6",
                ["Notifications:PlanInBackground"] = "false",
            },
            browser: true);

        var seeded = await SeedAccountsAndScheduleAsync(paid, ct);
        var admins = await EnrollAdminsAsync(paid);
        var merchantRoot = Path.Combine(ProjectPaths.Root, "src/frontend/intelibill");
        var adminRoot = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");

        using var staged = new MerchantWebBuild(merchantRoot);
        await using var merchantApi = await ProviderSwitchApiRelay.StartAsync(seeded.PackageA.Payer.Client.BaseAddress!, ct);
        await using var adminApi = await ProviderSwitchApiRelay.StartAsync(paid.Checkout.Delivery.LicensingApi.BaseAddress!, ct);
        await using var merchantWeb = await StartMerchantWebAsync(staged.Root, merchantApi.Origin, ct);
        await using var adminWeb = await StartAdminWebAsync(adminRoot, adminApi.Origin, ct);
        await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, adminWeb.Origin, ct);

        // Fixture creation signs in every role through this same IP before the browser session starts.
        await LicensingPostgreSqlFixture.ExecuteAsync(paid.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        await WriteFixtureAsync(scratch, BuildFixturePayload(paid, seeded, admins), ct);
        await RunPlaywrightAndCheckAsync(
            paid,
            seeded,
            admins,
            adminRoot,
            adminWeb.Origin,
            merchantWeb.Origin,
            scratch,
            evidence,
            grep,
            label,
            ct);
        await WritePostgresEvidenceAsync(paid, seeded, merchantRoot, adminRoot, evidence, grep, label, ct);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private async Task RunPlaywrightAndCheckAsync(
        SubscriptionRenewalFixture paid,
        SeededBrowserData seeded,
        BrowserAdmins admins,
        string adminRoot,
        string adminOrigin,
        string merchantOrigin,
        string scratch,
        string evidence,
        string grep,
        string label,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var start = BrowserStart(adminRoot, adminOrigin, merchantOrigin, scratch, evidence, grep);
        await using var browser = new OwnedProcess(start);
        var stdout = browser.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = browser.Process.StandardError.ReadToEndAsync(ct);
        await WatchBrowserSignalsAsync(browser.Process, paid, seeded, admins, adminOrigin, scratch, ct);
        await browser.Process.WaitForExitAsync(ct);
        var report = await stdout + await stderr;
        output.WriteLine(report);
        await File.WriteAllTextAsync(
            Path.Combine(evidence, $"playwright-{label}.log"),
            report + $"\nexit={browser.Process.ExitCode}\n",
            ct);
        Assert.True(
            browser.Process.ExitCode == 0
                && report.Contains("1 passed", StringComparison.Ordinal)
                && !report.Contains("skipped", StringComparison.OrdinalIgnoreCase),
            report);

        var finalJobIds = await ReadAccountJobIdsAsync(paid.Hosts.LicensingOwner, seeded.PackageA.Account, ct);
        if (label == "provider")
        {
            Assert.Equal(seeded.ExpectedJobIds.Length, finalJobIds.Length);
        }
        else
        {
            Assert.All(seeded.ExpectedJobIds, id => Assert.Contains(id, finalJobIds));
        }
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task WatchBrowserSignalsAsync(
        Process process,
        SubscriptionRenewalFixture paid,
        SeededBrowserData seeded,
        BrowserAdmins admins,
        string adminOrigin,
        string scratch,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        Guid? activeNorthRestriction = null;
        while (!process.HasExited)
        {
            await HandleClockSignalAsync(paid, scratch, ct);
            activeNorthRestriction = await HandleSuspensionSignalsAsync(
                paid,
                seeded,
                admins,
                adminOrigin,
                scratch,
                activeNorthRestriction,
                ct);
            await HandleRenewalSignalAsync(paid, seeded, scratch, ct);
            await HandleCapabilityRevocationSignalAsync(paid, adminOrigin, scratch, ct);
            await Task.Delay(50, ct);
        }
    }

    private static async Task HandleClockSignalAsync(SubscriptionRenewalFixture paid, string scratch, CancellationToken ct)
    {
        var req = Path.Combine(scratch, "advance-clock.req");
        if (!File.Exists(req))
        {
            return;
        }

        var text = (await File.ReadAllTextAsync(req, ct)).Trim();
        File.Delete(req);
        paid.At(DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal));
        await File.WriteAllTextAsync(Path.Combine(scratch, "advance-clock.ack"), text, ct);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<Guid?> HandleSuspensionSignalsAsync(
        SubscriptionRenewalFixture paid,
        SeededBrowserData seeded,
        BrowserAdmins admins,
        string adminOrigin,
        string scratch,
        Guid? currentRestriction,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var suspendReq = Path.Combine(scratch, "suspend-north.req");
        if (File.Exists(suspendReq))
        {
            File.Delete(suspendReq);
            await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, SessionRefreshCookieBrowser.Origin, ct);
            paid.Checkout.Trial.Catalogue.Clock.Advance(TimeSpan.FromSeconds(30));
            using var sec = await paid.Checkout.Trial.Catalogue.SignInOperatorAsync(admins.SecuritySeed, SecurityAdminEmail);
            currentRestriction = await RestrictionReleaseTests.SuspendAsync(
                sec, $"/api/admin/accounts/{seeded.PackageA.Account:D}/restrictions", "Shop", seeded.PackageA.Shops[0].ShopId);
            await LicenceNoticePlanningTests.RunPlannerPassAsync(paid.Hosts.Licensing.Services);
            await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, adminOrigin, ct);
            await File.WriteAllTextAsync(Path.Combine(scratch, "suspend-north.ack"), currentRestriction.Value.ToString("D"), ct);
        }

        var releaseReq = Path.Combine(scratch, "release-north.req");
        if (File.Exists(releaseReq) && currentRestriction is { } id)
        {
            File.Delete(releaseReq);
            await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, SessionRefreshCookieBrowser.Origin, ct);
            paid.Checkout.Trial.Catalogue.Clock.Advance(TimeSpan.FromSeconds(30));
            using var sec = await paid.Checkout.Trial.Catalogue.SignInOperatorAsync(admins.SecuritySeed, SecurityAdminEmail);
            await LicenceNoticePlanningTests.ReleaseRestrictionAsync(sec, seeded.PackageA.Account, id);
            await LicenceNoticePlanningTests.RunPlannerPassAsync(paid.Hosts.Licensing.Services);
            await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, adminOrigin, ct);
            await File.WriteAllTextAsync(Path.Combine(scratch, "release-north.ack"), "released", ct);
            return null;
        }

        return currentRestriction;
    }

    private static async Task HandleRenewalSignalAsync(
        SubscriptionRenewalFixture paid,
        SeededBrowserData seeded,
        string scratch,
        CancellationToken ct)
    {
        var req = Path.Combine(scratch, "renew-account-a.req");
        if (!File.Exists(req))
        {
            return;
        }

        File.Delete(req);
        await RenewAsync(seeded.PackageA, seeded.PaidTermA, "Month");
        await RefundRequestTests.DrainAsync(paid);
        await LicenceNoticePlanningTests.RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        await File.WriteAllTextAsync(Path.Combine(scratch, "renew-account-a.ack"), "renewed", ct);
    }

    private static async Task HandleCapabilityRevocationSignalAsync(
        SubscriptionRenewalFixture paid,
        string adminOrigin,
        string scratch,
        CancellationToken ct)
    {
        var trigger = Path.Combine(scratch, "revoke-billing-capability");
        if (!File.Exists(trigger))
        {
            return;
        }

        File.Delete(trigger);
        await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, SessionRefreshCookieBrowser.Origin, ct);
        paid.Checkout.Trial.Catalogue.Clock.Advance(TimeSpan.FromSeconds(30));
        await paid.Checkout.Trial.Catalogue.GrantAsync(BillingAdminEmail, "security-administrator");
        await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(paid.Checkout, adminOrigin, ct);
        await File.WriteAllTextAsync(Path.Combine(scratch, "billing-revoked"), "revoked", ct);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task WritePostgresEvidenceAsync(
        SubscriptionRenewalFixture paid,
        SeededBrowserData seeded,
        string merchantRoot,
        string adminRoot,
        string evidence,
        string grep,
        string label,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var finalJobCount = (await ReadAccountJobIdsAsync(paid.Hosts.LicensingOwner, seeded.PackageA.Account, ct)).Length;
        var adminIndexSha256 = InvoiceAttachmentTests.Hash(
            await File.ReadAllBytesAsync(Path.Combine(adminRoot, "dist/ADMIN/browser/index.html"), ct));
        var merchantIndexSha256 = InvoiceAttachmentTests.Hash(
            await File.ReadAllBytesAsync(Path.Combine(merchantRoot, "dist/INVENTORY/browser/index.html"), ct));
        await File.WriteAllTextAsync(
            Path.Combine(evidence, $"browser-postgres-{label}.json"),
            JsonSerializer.Serialize(
                new
                {
                    boundary =
                        "Shipping admin and merchant web builds, real APIs, real PostgreSQL, local simulator and " +
                        "fixtures only. No live delivery or provider verification.",
                    caseName = grep,
                    accountA = seeded.PackageA.Account,
                    accountB = seeded.PackageB.Account,
                    paidTermA = seeded.PaidTermA,
                    concurrentInserted = seeded.ConcurrentInserted,
                    freshDiScopeReplayInserted = seeded.FreshScopeReplayInserted,
                    dueCountsAtFeb22 = new { before = seeded.PaidBefore, equal = seeded.PaidEqual, after = seeded.PaidAfter },
                    trialThresholds = seeded.TrialDue.Select(item => new { item.Threshold, item.DueAt }),
                    jobCountBeforeBrowser = seeded.ExpectedJobIds.Length,
                    jobCountAfterBrowser = finalJobCount,
                    contactJobsPersisted = (await LicenceNoticePlanningTests.ReadJobsForRecipientAsync(
                        paid.Hosts.LicensingOwner,
                        seeded.PackageA.Account,
                        LicenseNoticesV1.ScopeAccount,
                        Licensing.Application.Notifications.NotificationPlanner.EmailRecipientKey(seeded.Contact.Email))).Count,
                    adminIndexSha256,
                    merchantIndexSha256,
                },
                Indented),
            ct);
    }

    private static async Task WriteFixtureAsync(string scratch, object payload, CancellationToken ct)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var file = new FileStream(Path.Combine(scratch, "fixture.json"), options);
        await JsonSerializer.SerializeAsync(file, payload, cancellationToken: ct);
    }

    private static ProcessStartInfo BrowserStart(
        string adminRoot,
        string adminOrigin,
        string merchantOrigin,
        string scratch,
        string evidence,
        string grep)
    {
        var start = new ProcessStartInfo("bun")
        {
            WorkingDirectory = adminRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] { "x", "playwright", "test", "--config", Config, "--grep", grep })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["LICENCE_NOTICE_PLANNING_ADMIN_WEB"] = adminOrigin;
        start.Environment["LICENCE_NOTICE_PLANNING_MERCHANT_WEB"] = merchantOrigin;
        start.Environment["LICENCE_NOTICE_PLANNING_TEMPORARY"] = scratch;
        start.Environment["LICENCE_NOTICE_PLANNING_EVIDENCE_DIR"] = evidence;
        start.Environment["NODE_PATH"] = Path.Combine(adminRoot, "node_modules");
        return start;
    }

    private static async Task<long> CountDueAsync(NpgsqlConnectionStringBuilder settings, Guid accountId, DateTimeOffset at)
    {
        await using var conn = new NpgsqlConnection(settings.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM public.notification_jobs WHERE account_id = $1 AND due_at <= $2",
            conn);
        cmd.Parameters.AddWithValue(accountId);
        cmd.Parameters.AddWithValue(at);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<Guid[]> ReadAccountJobIdsAsync(NpgsqlConnectionStringBuilder settings, Guid accountId, CancellationToken ct)
    {
        var list = new List<Guid>();
        await using var conn = new NpgsqlConnection(settings.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id FROM public.notification_jobs WHERE account_id = $1 ORDER BY due_at ASC, id ASC",
            conn);
        cmd.Parameters.AddWithValue(accountId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(reader.GetGuid(0));
        }

        return [.. list];
    }

    private sealed record BrowserAdmins(string BillingSeed, string SupportSeed, string SecuritySeed);

    private sealed record SeededBrowserData(
        SubscriptionRenewalFixture.Package PackageA,
        SubscriptionRenewalFixture.Package PackageB,
        Guid PaidTermA,
        Merchant Staff,
        Merchant BillingManager,
        Merchant Contact,
        Merchant TrialOwner,
        int ConcurrentInserted,
        int FreshScopeReplayInserted,
        long PaidBefore,
        long PaidEqual,
        long PaidAfter,
        (string Threshold, DateTimeOffset DueAt)[] TrialDue,
        Guid[] ExpectedJobIds);
}

internal sealed class LicenceNoticePlanningBrowserFactAttribute : FactAttribute
{
    public LicenceNoticePlanningBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("LICENCE_NOTICE_PLANNING_RUN_BROWSER") != "1")
        {
            Skip = "Set LICENCE_NOTICE_PLANNING_RUN_BROWSER=1 after building both shipping web apps.";
        }
    }
}
