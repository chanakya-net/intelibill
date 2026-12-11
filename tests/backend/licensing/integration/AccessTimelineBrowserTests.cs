using System.Diagnostics;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// AccessTimeline real-stack Chromium check: the shipping admin build over real provider sign-in, PostgreSQL, a simulator
/// purchase, a merchant-signed permit observation and signed loopback delivery. Fixture evidence only.
/// </summary>
public sealed class AccessTimelineBrowserTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly string[] Roles = ["support", "billing", "licensing-manager", "security-administrator"];

    private sealed record Operator(string Email, string Seed);

    private sealed record Workflows(Guid TransferAccount, Guid DestinationAccount, Guid HandoffAccount, Guid Exception);

    private sealed record Seeded(Package Package, DevicePermitObservationTests.Permit Permit, Guid Restriction, DateTimeOffset EvaluatedAt);

    [ManualPaymentBrowserFact]
    [Trait("Category", "Browser")]
    public async Task OperatorTimelineExplainsAccessAndPropagation()
    {
        var evidence = Environment.GetEnvironmentVariable("ACCESS_TIMELINE_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence), "Set ACCESS_TIMELINE_EVIDENCE_DIR.");
        var scratch = Directory.CreateTempSubdirectory("access-timeline-admin-");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        try
        {
            await RunAsync(scratch.FullName, evidence, limit.Token);
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private async Task RunAsync(string scratch, string evidence, CancellationToken ct)
    {
        Directory.CreateDirectory(evidence);
        var root = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var transfer = await CoverageTransferConsentTests.StartAsync(database, key, browser: true);
        var f = transfer.F;
        var workflows = await SeedWorkflowsAsync(transfer);
        // Independent fixture accounts share the loopback login bucket while creating their merchant sessions.
        await LicensingPostgreSqlFixture.ExecuteAsync(f.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        f.At(CapacityIncreaseQuoteTests.January31);
        var seeded = await SeedAsync(f);
        await WriteCredentialsAsync(f, seeded, workflows, scratch, ct);
        await using var relay = await ProviderSwitchApiRelay.StartAsync(f.Checkout.Delivery.LicensingApi.BaseAddress!, ct);
        await using var web = await StartAdminWebAsync(root, relay.Origin, ct);
        await ManualPaymentBrowserTests.SetFixtureBrowserOriginAsync(f.Checkout, web.Origin, ct);
        await using var browser = new OwnedProcess(BrowserStart(root, web.Origin, scratch, evidence));
        var stdout = browser.Process.StandardOutput.ReadToEndAsync(ct);
        var stderr = browser.Process.StandardError.ReadToEndAsync(ct);
        await AcknowledgeOnSignalAsync(f, browser.Process, scratch, ct);
        await browser.Process.WaitForExitAsync(ct);
        var log = await stdout + await stderr;
        await File.WriteAllTextAsync(Path.Combine(evidence, "playwright.log"), log, ct);
        Assert.True(browser.Process.ExitCode == 0 && log.Contains("1 passed") && !log.Contains("skipped"), log);
        await WriteEvidenceAsync(f, seeded, evidence, ct);
    }

    /// <summary>A paid shop with an outstanding observed permit and a Trading suspension awaiting its merchant receipt.</summary>
    private static async Task<Seeded> SeedAsync(SubscriptionRenewalFixture f)
    {
        // The proven CoverageException path: three paid shops, an uncovered fourth, and a real permit for the trading shop.
        var (package, _) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(f);
        var permit = await CoverageExceptionTests.IssueRealPermitAsync(
            f,
            package.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var delivery = f.Checkout.Delivery;
        // Keep the catalogue's TOTP clock behind wall time so the browser's later sign-in steps are never replays.
        using var platform = await f.Checkout.Trial.Catalogue.SignInOwnerAsync();
        using var security = await AccessTimelineTests.SignInRoleAsync(delivery, platform, "security-administrator",
            "access-timeline-cs-security@example.test");
        var restriction = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{package.Account:D}/restrictions",
            "Shop",
            package.Shops[2].ShopId, "Trading");
        await DeliverSourceAsync(f);
        var status = await f.ScalarAsync($"""
            SELECT o.status FROM public.operational_restriction_deliveries d
            JOIN public.entitlement_outbox o ON o.event_id = d.event_id WHERE d.restriction_id = '{restriction:D}'
            """);
        Assert.Equal("AwaitingAcknowledgement", status);
        return new(package, permit, restriction, f.Checkout.CheckoutClock.Now);
    }

    private static async Task<Workflows> SeedWorkflowsAsync(CoverageTransferConsentTests.Scenario transfer)
    {
        var f = transfer.F;
        var manager = f.Checkout.Trial.CatalogueManager!;
        await CoverageTransferApprovalTests.ApplyTransferAsync(transfer, manager);
        f.At(CapacityIncreaseQuoteTests.January31);
        var (package, term) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(f);
        var permit = await CoverageExceptionTests.IssueRealPermitAsync(
            f,
            package.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var id = await CoverageExceptionTests.CreateConsentedExceptionAsync(f, package, term, CoverageExceptionTests.EarlyStart,
            permit.ValidUntil, "CourtesyBridge", permit.ValidUntil);
        var preview = await CoverageExceptionTests.AdminPreviewAsync(manager, package.Account, id);
        using var approved = await CoverageExceptionTests.AdminApproveAsync(manager, package.Account, id, Guid.NewGuid(), preview,
            "Approve the reviewed branch replacement.");
        Assert.True(approved.StatusCode == System.Net.HttpStatusCode.Created, await approved.Content.ReadAsStringAsync());
        await CoverageExceptionTests.DrainExceptionProtocolAsync(f);
        return new(transfer.Source.Account, transfer.Destination.Account, package.Account, id);
    }

    private static async Task WriteCredentialsAsync(
        SubscriptionRenewalFixture f,
        Seeded seeded,
        Workflows workflows,
        string scratch,
        CancellationToken ct)
    {
        var catalogue = f.Checkout.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        var operators = new Dictionary<string, Operator>();
        foreach (var role in Roles)
        {
            var email = $"access-timeline-{role}@example.test";
            operators[role] = new(email, await InvoiceAttachmentTests.EnrollAsync(f.Checkout, owner, email, role));
        }
        catalogue.Clock.Advance(TimeSpan.FromSeconds(30));
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var file = new FileStream(Path.Combine(scratch, "fixture.json"), options);
        await JsonSerializer.SerializeAsync(file, new
        {
            operators,
            password = AuditHistoryTests.InviteePassword,
            step = f.Hosts.Fixture.Clock.GetUtcNow().ToUnixTimeSeconds() / 30,
            account = seeded.Package.Account,
            shop = seeded.Package.Shops[2].ShopId,
            restriction = seeded.Restriction,
            permitEnd = seeded.Permit.ValidUntil,
            evaluatedAt = seeded.EvaluatedAt,
            transferAccount = workflows.TransferAccount,
            destinationAccount = workflows.DestinationAccount,
            handoffAccount = workflows.HandoffAccount,
            exception = workflows.Exception,
        }, cancellationToken: ct);
    }

    private static ProcessStartInfo BrowserStart(string root, string origin, string scratch, string evidence)
    {
        var start = new ProcessStartInfo("bun") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Arguments = "x playwright test --config ../../../tests/backend/licensing/browser/playwright.access-timeline.config.ts";
        start.Environment["ACCESS_TIMELINE_ADMIN_WEB"] = origin;
        start.Environment["ACCESS_TIMELINE_TEMPORARY"] = scratch;
        start.Environment["ACCESS_TIMELINE_EVIDENCE_DIR"] = evidence;
        start.Environment["NODE_PATH"] = Path.Combine(root, "node_modules");
        return start;
    }

    /// <summary>When the page has shown the pending target, deliver it and the merchant's signed receipt.</summary>
    private static async Task AcknowledgeOnSignalAsync(SubscriptionRenewalFixture f, Process process, string scratch, CancellationToken ct)
    {
        while (!process.HasExited && !File.Exists(Path.Combine(scratch, "ack.req")))
        {
            await Task.Delay(30, ct);
        }

        if (process.HasExited)
        {
            return;
        }

        await f.Checkout.Delivery.DrainAsync(false);
        await File.WriteAllTextAsync(Path.Combine(scratch, "ack.ack"), "delivered", ct);
    }

    private static async Task DeliverSourceAsync(SubscriptionRenewalFixture f)
    {
        var delivery = f.Checkout.Delivery;
        var latest = new[] { delivery.Transport.LeaseClock.Now, f.Hosts.Fixture.Clock.Now, f.Checkout.CheckoutClock.Now }.Max();
        delivery.Transport.LeaseClock.Now = latest.AddSeconds(1);
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
    }

    private static async Task WriteEvidenceAsync(SubscriptionRenewalFixture f, Seeded seeded, string evidence, CancellationToken ct)
    {
        var receipts = await f.ScalarAsync($"""
            SELECT string_agg(o.status, ',' ORDER BY s.shop_revision) FROM entitlement_snapshots s
            JOIN entitlement_outbox o USING (event_id) WHERE s.shop_id = '{seeded.Package.Shops[2].ShopId:D}'
            """);
        var observation = new
        {
            account = seeded.Package.Account,
            shop = seeded.Package.Shops[2].ShopId,
            restriction = seeded.Restriction,
            permitNotBefore = seeded.Permit.NotBefore,
            permitEnd = seeded.Permit.ValidUntil,
            evaluatedAt = seeded.EvaluatedAt,
            outboxStatusesByShopRevision = receipts,
            browser = "Chromium, 1 passed, zero skips",
            roles = Roles,
            languages = new[] { "en-IN", "hi-IN" },
            viewport = 390,
            transport = "Local simulator purchase, merchant-signed permit observation, signed loopback delivery",
            limits = "Fixture evidence only; no live provider, production delivery or real device was verified.",
        };
        await File.WriteAllTextAsync(Path.Combine(evidence, "access-timeline-browser.json"), JsonSerializer.Serialize(observation), ct);
    }
}
