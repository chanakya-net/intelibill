using System.Diagnostics;
using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// AccessAttention real-stack Chromium check: shipping admin build over real password+TOTP sign-in, PostgreSQL, observed and
/// unavailable device permit states, signed loopback delivery, ending exceptions, and reviewed recovery focus.
/// Fixture evidence only.
/// </summary>
public sealed class AccessAttentionBrowserTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly string[] Roles = ["security-administrator", "licensing-manager", "platform-owner"];
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private const string RecoveryTargetEmail = "access-attention-browser-target@example.test";

    private sealed record Operator(string Email, string Seed);

    private sealed record ExceptionSeeds(Guid BridgeAccount, Guid BridgeException, Guid GrantAccount, Guid GrantId, Guid GrantTermId);

    private sealed record Seeded(
        Package StalePackage,
        Guid ObservedRestriction,
        Guid UnavailableRestriction,
        DevicePermitObservationTests.Permit Permit,
        ExceptionSeeds Exceptions,
        Guid RecoveryId,
        DateTimeOffset EvaluatedAt);

    [ManualPaymentBrowserFact]
    [Trait("Category", "Browser")]
    public async Task OperatorOpensAuthorizedAccessAttention()
    {
        var evidence = Environment.GetEnvironmentVariable("ACCESS_ATTENTION_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence), "Set ACCESS_ATTENTION_EVIDENCE_DIR.");
        var scratch = Directory.CreateTempSubdirectory("access-attention-admin-");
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
        await using var f = await CoverageExceptionTests.StartPermitFixtureAsync(
            database,
            key,
            CapacityIncreaseQuoteTests.January31,
            browser: true);
        var seeded = await SeedAsync(f);
        await WriteCredentialsAsync(f, seeded, scratch, ct);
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

    private static async Task<Seeded> SeedAsync(SubscriptionRenewalFixture f)
    {
        var exceptions = await SeedExceptionsAsync(f);
        await LicensingPostgreSqlFixture.ExecuteAsync(f.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        f.At(CapacityIncreaseQuoteTests.January31);
        var (stalePkg, _) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(f);
        var permit = await CoverageExceptionTests.IssueRealPermitAsync(
            f,
            stalePkg.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var delivery = f.Checkout.Delivery;
        using var platform = await f.Checkout.Trial.Catalogue.SignInOwnerAsync();
        using var security = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "security-administrator",
            "access-attention-browser-seed-security@example.test");
        var observedRestr = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{stalePkg.Account:D}/restrictions",
            "Shop",
            stalePkg.Shops[2].ShopId,
            "Trading");
        var unavailableRestr = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{stalePkg.Account:D}/restrictions",
            "Shop",
            stalePkg.Shops[1].ShopId,
            "Trading");
        await DeliverSourceAsync(f);
        var recoveryId = await SeedRecoveryAsync(f, platform);
        return new(stalePkg, observedRestr, unavailableRestr, permit, exceptions, recoveryId, f.Checkout.CheckoutClock.Now);
    }

    private static async Task<ExceptionSeeds> SeedExceptionsAsync(SubscriptionRenewalFixture f)
    {
        var manager = f.Checkout.Trial.CatalogueManager!;
        var (bridgePkg, bridgeTerm) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(f);
        var bridgePermit = await CoverageExceptionTests.IssueRealPermitAsync(
            f,
            bridgePkg.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var bridgeException = await CoverageExceptionTests.CreateConsentedExceptionAsync(
            f,
            bridgePkg,
            bridgeTerm,
            CoverageExceptionTests.EarlyStart,
            bridgePermit.ValidUntil,
            "CourtesyBridge",
            bridgePermit.ValidUntil);
        var preview = await CoverageExceptionTests.AdminPreviewAsync(manager, bridgePkg.Account, bridgeException);
        using var approved = await CoverageExceptionTests.AdminApproveAsync(
            manager,
            bridgePkg.Account,
            bridgeException,
            Guid.NewGuid(),
            preview,
            "Approve courtesy bridge for AccessAttention browser proof.");
        Assert.True(approved.StatusCode == HttpStatusCode.Created, await approved.Content.ReadAsStringAsync());
        await CoverageExceptionTests.DrainExceptionProtocolAsync(f);
        var grantPkg = await f.PackageAsync(1, ["Browser Grant Shop"]);
        var grant = await ComplimentaryGrantFixture.GrantAsync(
            manager,
            grantPkg.Account,
            ComplimentaryGrantFixture.Draft(
                [grantPkg.Shops[0].ShopId],
                CoverageExceptionTests.EarlyStart,
                CoverageExceptionTests.EarlyStart.AddDays(5)));
        return new(
            bridgePkg.Account,
            bridgeException,
            grantPkg.Account,
            grant.GetProperty("grantId").GetGuid(),
            grant.GetProperty("termId").GetGuid());
    }

    private static async Task<Guid> SeedRecoveryAsync(SubscriptionRenewalFixture f, SessionRefreshCookieBrowser platform)
    {
        _ = await InvoiceAttachmentTests.EnrollAsync(f.Checkout, platform, RecoveryTargetEmail, "support");
        var catalogue = f.Checkout.Trial.Catalogue;
        var targetTime = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(10);
        if (targetTime > catalogue.Clock.GetUtcNow())
        {
            catalogue.Clock.Advance(targetTime - catalogue.Clock.GetUtcNow());
        }

        using var liveOwner = await catalogue.SignInOwnerAsync();
        using var reset = await ComplimentaryGrantFixture.PostAsync(
            liveOwner,
            "/api/admin/recovery/resets",
            new
            {
                email = RecoveryTargetEmail,
                reason = "authenticator-lost",
                verification = "video-call",
                evidenceReference = "SEC-2028-9307",
                confirmed = true,
            });
        var resetBody = await reset.Content.ReadAsStringAsync();
        Assert.True(reset.StatusCode == HttpStatusCode.Created, resetBody);
        return JsonElement.Parse(resetBody).GetProperty("recoveryId").GetGuid();
    }

    private static async Task WriteCredentialsAsync(SubscriptionRenewalFixture f, Seeded seeded, string scratch, CancellationToken ct)
    {
        var catalogue = f.Checkout.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        var operators = new Dictionary<string, Operator>();
        foreach (var role in Roles)
        {
            var email = $"access-attention-browser-{role}@example.test";
            operators[role] = new(email, await InvoiceAttachmentTests.EnrollAsync(f.Checkout, owner, email, role));
        }

        catalogue.Clock.Advance(TimeSpan.FromSeconds(30));
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var file = new FileStream(Path.Combine(scratch, "fixture.json"), options);
        await JsonSerializer.SerializeAsync(
            file,
            new
            {
                operators,
                password = AuditHistoryTests.InviteePassword,
                step = f.Hosts.Fixture.Clock.GetUtcNow().ToUnixTimeSeconds() / 30,
                staleAccount = seeded.StalePackage.Account,
                observedShop = seeded.StalePackage.Shops[2].ShopId,
                unavailableShop = seeded.StalePackage.Shops[1].ShopId,
                observedRestriction = seeded.ObservedRestriction,
                unavailableRestriction = seeded.UnavailableRestriction,
                permitEnd = seeded.Permit.ValidUntil,
                bridgeAccount = seeded.Exceptions.BridgeAccount,
                bridgeException = seeded.Exceptions.BridgeException,
                grantAccount = seeded.Exceptions.GrantAccount,
                grantId = seeded.Exceptions.GrantId,
                grantTermId = seeded.Exceptions.GrantTermId,
                recoveryId = seeded.RecoveryId,
                targetEmail = RecoveryTargetEmail,
            },
            cancellationToken: ct);
    }

    private static ProcessStartInfo BrowserStart(string root, string origin, string scratch, string evidence)
    {
        var start = new ProcessStartInfo("bun")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Arguments = "x playwright test --config ../../../tests/backend/licensing/browser/playwright.access-attention.config.ts";
        start.Environment["ACCESS_ATTENTION_ADMIN_WEB"] = origin;
        start.Environment["ACCESS_ATTENTION_TEMPORARY"] = scratch;
        start.Environment["ACCESS_ATTENTION_EVIDENCE_DIR"] = evidence;
        start.Environment["NODE_PATH"] = Path.Combine(root, "node_modules");
        return start;
    }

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
            SELECT string_agg(o.status, ',' ORDER BY s.shop_revision) FROM public.entitlement_snapshots s
            JOIN public.entitlement_outbox o USING (event_id) WHERE s.shop_id = '{seeded.StalePackage.Shops[2].ShopId:D}'
            """);
        var observation = new
        {
            staleAccount = seeded.StalePackage.Account,
            observedShop = seeded.StalePackage.Shops[2].ShopId,
            unavailableShop = seeded.StalePackage.Shops[1].ShopId,
            observedRestriction = seeded.ObservedRestriction,
            unavailableRestriction = seeded.UnavailableRestriction,
            permitNotBefore = seeded.Permit.NotBefore,
            permitEnd = seeded.Permit.ValidUntil,
            bridgeException = seeded.Exceptions.BridgeException,
            grantId = seeded.Exceptions.GrantId,
            recoveryId = seeded.RecoveryId,
            evaluatedAt = seeded.EvaluatedAt,
            outboxStatusesByShopRevision = receipts,
            browser = "Chromium, 1 passed, zero skips",
            roles = Roles,
            languages = new[] { "en-IN", "hi-IN" },
            viewports = new[] { 1440, 390 },
            transport = "Local simulator purchase, merchant-signed permit observation, signed loopback delivery",
            limits = "Fixture evidence only; no live provider, production delivery or real device was verified.",
        };
        await File.WriteAllTextAsync(
            Path.Combine(evidence, "access-attention-browser.json"),
            JsonSerializer.Serialize(observation, IndentedJson),
            ct);
    }
}
