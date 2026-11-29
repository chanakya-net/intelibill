using System.Diagnostics;
using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.P0308Fixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// P07-07 real-stack Chromium check: shipping admin build over real password+TOTP sign-in, PostgreSQL, observed and
/// unavailable device permit states, signed loopback delivery, ending exceptions, and reviewed recovery focus.
/// Fixture evidence only.
/// </summary>
public sealed class P0707BrowserTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly string[] Roles = ["security-administrator", "licensing-manager", "platform-owner"];
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private const string RecoveryTargetEmail = "p0707-browser-target@example.test";

    private sealed record Operator(string Email, string Seed);

    private sealed record ExceptionSeeds(Guid BridgeAccount, Guid BridgeException, Guid GrantAccount, Guid GrantId, Guid GrantTermId);

    private sealed record Seeded(
        Package StalePackage,
        Guid ObservedRestriction,
        Guid UnavailableRestriction,
        P0507Tests.Permit Permit,
        ExceptionSeeds Exceptions,
        Guid RecoveryId,
        DateTimeOffset EvaluatedAt);

    [P0306BrowserFact]
    [Trait("Category", "Browser")]
    public async Task OperatorOpensAuthorizedAccessAttention()
    {
        var evidence = Environment.GetEnvironmentVariable("P0707_EVIDENCE_DIR");
        Assert.False(string.IsNullOrWhiteSpace(evidence), "Set P0707_EVIDENCE_DIR.");
        var scratch = Directory.CreateTempSubdirectory("p0707-admin-");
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
        await using var f = await P0606Tests.StartPermitFixtureAsync(database, key, P0601Tests.January31, browser: true);
        var seeded = await SeedAsync(f);
        await WriteCredentialsAsync(f, seeded, scratch, ct);
        await using var relay = await P0310ApiRelay.StartAsync(f.Checkout.Delivery.LicensingApi.BaseAddress!, ct);
        await using var web = await StartAdminWebAsync(root, relay.Origin, ct);
        await P0306BrowserTests.SetFixtureBrowserOriginAsync(f.Checkout, web.Origin, ct);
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

    private static async Task<Seeded> SeedAsync(P0308Fixture f)
    {
        var exceptions = await SeedExceptionsAsync(f);
        await LicensingPostgreSqlFixture.ExecuteAsync(f.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        f.At(P0601Tests.January31);
        var (stalePkg, _) = await P0606Tests.PrepareWithTradingNorthAsync(f);
        var permit = await P0606Tests.IssueRealPermitAsync(f, stalePkg.Shops[2], P0606Tests.EarlyStart, deliverObservation: true);
        var delivery = f.Checkout.Delivery;
        using var platform = await f.Checkout.Trial.Catalogue.SignInOwnerAsync();
        using var security = await P0704Tests.SignInRoleAsync(
            delivery,
            platform,
            "security-administrator",
            "p0707-browser-seed-security@example.test");
        var observedRestr = await P0404Tests.SuspendAsync(
            security,
            $"/api/admin/accounts/{stalePkg.Account:D}/restrictions",
            "Shop",
            stalePkg.Shops[2].ShopId,
            "Trading");
        var unavailableRestr = await P0404Tests.SuspendAsync(
            security,
            $"/api/admin/accounts/{stalePkg.Account:D}/restrictions",
            "Shop",
            stalePkg.Shops[1].ShopId,
            "Trading");
        await DeliverSourceAsync(f);
        var recoveryId = await SeedRecoveryAsync(f, platform);
        return new(stalePkg, observedRestr, unavailableRestr, permit, exceptions, recoveryId, f.Checkout.CheckoutClock.Now);
    }

    private static async Task<ExceptionSeeds> SeedExceptionsAsync(P0308Fixture f)
    {
        var manager = f.Checkout.Trial.CatalogueManager!;
        var (bridgePkg, bridgeTerm) = await P0606Tests.PrepareWithTradingNorthAsync(f);
        var bridgePermit = await P0606Tests.IssueRealPermitAsync(f, bridgePkg.Shops[2], P0606Tests.EarlyStart, deliverObservation: true);
        var bridgeException = await P0606Tests.CreateConsentedExceptionAsync(
            f,
            bridgePkg,
            bridgeTerm,
            P0606Tests.EarlyStart,
            bridgePermit.ValidUntil,
            "CourtesyBridge",
            bridgePermit.ValidUntil);
        var preview = await P0606Tests.AdminPreviewAsync(manager, bridgePkg.Account, bridgeException);
        using var approved = await P0606Tests.AdminApproveAsync(
            manager,
            bridgePkg.Account,
            bridgeException,
            Guid.NewGuid(),
            preview,
            "Approve courtesy bridge for P07-07 browser proof.");
        Assert.True(approved.StatusCode == HttpStatusCode.Created, await approved.Content.ReadAsStringAsync());
        await P0606Tests.DrainExceptionProtocolAsync(f);
        var grantPkg = await f.PackageAsync(1, ["Browser Grant Shop"]);
        var grant = await P0212Fixture.GrantAsync(
            manager,
            grantPkg.Account,
            P0212Fixture.Draft([grantPkg.Shops[0].ShopId], P0606Tests.EarlyStart, P0606Tests.EarlyStart.AddDays(5)));
        return new(
            bridgePkg.Account,
            bridgeException,
            grantPkg.Account,
            grant.GetProperty("grantId").GetGuid(),
            grant.GetProperty("termId").GetGuid());
    }

    private static async Task<Guid> SeedRecoveryAsync(P0308Fixture f, P0110CookieBrowser platform)
    {
        _ = await P0611Tests.EnrollAsync(f.Checkout, platform, RecoveryTargetEmail, "support");
        var catalogue = f.Checkout.Trial.Catalogue;
        var targetTime = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(10);
        if (targetTime > catalogue.Clock.GetUtcNow())
        {
            catalogue.Clock.Advance(targetTime - catalogue.Clock.GetUtcNow());
        }

        using var liveOwner = await catalogue.SignInOwnerAsync();
        using var reset = await P0212Fixture.PostAsync(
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
        return JsonDocument.Parse(resetBody).RootElement.GetProperty("recoveryId").GetGuid();
    }

    private static async Task WriteCredentialsAsync(P0308Fixture f, Seeded seeded, string scratch, CancellationToken ct)
    {
        var catalogue = f.Checkout.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        var operators = new Dictionary<string, Operator>();
        foreach (var role in Roles)
        {
            var email = $"p0707-browser-{role}@example.test";
            operators[role] = new(email, await P0611Tests.EnrollAsync(f.Checkout, owner, email, role));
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
                password = P0114Tests.InviteePassword,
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
        start.Arguments = "x playwright test --config ../../../tests/backend/licensing/browser/playwright.p0707.config.ts";
        start.Environment["P0707_ADMIN_WEB"] = origin;
        start.Environment["P0707_TEMPORARY"] = scratch;
        start.Environment["P0707_EVIDENCE_DIR"] = evidence;
        start.Environment["NODE_PATH"] = Path.Combine(root, "node_modules");
        return start;
    }

    private static async Task AcknowledgeOnSignalAsync(P0308Fixture f, Process process, string scratch, CancellationToken ct)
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

    private static async Task DeliverSourceAsync(P0308Fixture f)
    {
        var delivery = f.Checkout.Delivery;
        var latest = new[] { delivery.Transport.LeaseClock.Now, f.Hosts.Fixture.Clock.Now, f.Checkout.CheckoutClock.Now }.Max();
        delivery.Transport.LeaseClock.Now = latest.AddSeconds(1);
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
    }

    private static async Task WriteEvidenceAsync(P0308Fixture f, Seeded seeded, string evidence, CancellationToken ct)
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
            Path.Combine(evidence, "p0707-browser.json"),
            JsonSerializer.Serialize(observation, IndentedJson),
            ct);
    }
}
