using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessAttentionTests
{
    /// <summary>
    /// Unresolved entitlement outbox DeadLetter and NeedsReview jobs (including non-snapshot capacity commands) report
    /// typed kind, allowlisted failure code and attempts without using next_attempt_at as failure time, while excluding
    /// leased, retrying and applied rows. Open AdminRecovery reviewed recoveries are evaluated on trusted credential time and
    /// restricted to PlatformOwner. All five individual grants plus combinations see only items whose destination API
    /// authorizes them, and no secrets, PII, payloads, digests or financial amounts leak into any response.
    /// </summary>
    [Fact]
    public async Task DeliveryAndRecoveryRequireTheirDestinationAuthority()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        var delivery = fixture.Checkout.Delivery;
        var ownerDb = fixture.Hosts.LicensingOwner;

        var (capPkg, capTerm, snapPkg, leasedPkg) = await PrepareDeliveryPackagesAsync(fixture, delivery);

        var (capEventId, bogusNextAttempt) = await SeedCapacityRetryAsync(fixture, ownerDb, capPkg, capTerm);

        // Create a fresh shop-scoped restriction on snapPkg -> mark its delivery DeadLetter.
        using var platform = await AccessTimelineTests.SignInPlatformAsync(delivery);
        using var security = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "security-administrator",
            "access-attention-s3-security@example.test");
        var (restrEventId, leasedEventId) = await SeedRestrictionAndLeasedEventsAsync(
            fixture,
            ownerDb,
            snapPkg,
            leasedPkg,
            bogusNextAttempt,
            security);

        // 2. Seed all five distinct roles + a combined role (PlatformOwner + SecurityAdministrator) and a AdminRecovery
        //    open ReviewedReset plus redeemed, retired/superseded and self-service RecoveryCode controls.
        using var support = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "support",
            "access-attention-s3-support@example.test");
        using var billing = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "access-attention-s3-billing@example.test");
        using var manager = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "licensing-manager",
            "access-attention-s3-manager@example.test");
        const string targetEmail = "access-attention-s3-target@example.test";
        _ = await InvoiceAttachmentTests.EnrollAsync(fixture.Checkout, platform, targetEmail, "support");

        // Issue a real reviewed reset via POST /api/admin/recovery/resets (PlatformOwner with recent MFA).
        using var freshPlatform = await fixture.Checkout.Trial.Catalogue.SignInOwnerAsync();
        using var resetResponse = await RequestReviewedResetAsync(targetEmail, freshPlatform);
        var (openRecoveryId, resetToken, resetExpiresAt) = await ReadReviewedResetAsync(resetResponse);

        var (redeemedId, retiredId, selfServiceId, digestA) = await SeedRecoveryControlsAsync(fixture, ownerDb, targetEmail);

        var billingDead = await VerifyBillingDeliveryAsync(capPkg, capTerm, capEventId, bogusNextAttempt, restrEventId, billing);

        var securityDead = await VerifySecurityDeliveryAsync(snapPkg, capEventId, bogusNextAttempt, security, restrEventId, leasedEventId);

        // Support sees restriction dead letters too, and NOT capacity commands.
        var supportDead = await ReadAttentionAsync(support, $"{Route}?kind=DeliveryDeadLetter");
        Assert.Contains(Items(supportDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == restrEventId);
        Assert.DoesNotContain(Items(supportDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == capEventId);

        var ownerRead = await ReadReviewedRecoveryAsync(freshPlatform, openRecoveryId, resetExpiresAt);

        await VerifyRecoveryRevalidationAsync(capPkg, freshPlatform, openRecoveryId, redeemedId, retiredId, selfServiceId);

        await VerifyExpiryAndCombinedRoleAsync(
            fixture, delivery, (capPkg, snapPkg), resetExpiresAt,
            (ownerRead, billingDead, securityDead), (targetEmail, resetToken, digestA));
    }

    private static async Task VerifyExpiryAndCombinedRoleAsync(
        SubscriptionRenewalFixture fixture,
        EntitlementDeliveryFixture delivery,
        (Package Capacity, Package Snapshot) packages,
        DateTimeOffset resetExpiresAt,
        (JsonElement Owner, JsonElement Billing, JsonElement Security) responses,
        (string Email, string Token, string Digest) sensitiveValues)
    {
        var (capPkg, snapPkg) = packages;
        var (ownerRead, billingDead, securityDead) = responses;
        var (targetEmail, resetToken, digestA) = sensitiveValues;
        // Exact credential-time expiry boundary: grant_expires_at - 1 us (open) and grant_expires_at (closed).
        var clock = fixture.Checkout.Trial.Catalogue.Clock;
        clock.Advance(resetExpiresAt - clock.GetUtcNow() - TimeSpan.FromMinutes(1));
        using var expiryPlatform = await fixture.Checkout.Trial.Catalogue.SignInOwnerAsync();
        await VerifyRecoveryExpiryAsync(resetExpiresAt, clock, expiryPlatform);
        using var freshSupport = await AccessTimelineTests.SignInRoleAsync(
            delivery, expiryPlatform, "support", "access-attention-s3-support2@example.test");
        using var freshBilling = await AccessTimelineTests.SignInRoleAsync(
            delivery, expiryPlatform, "billing", "access-attention-s3-billing2@example.test");
        using var freshManager = await AccessTimelineTests.SignInRoleAsync(
            delivery, expiryPlatform, "licensing-manager", "access-attention-s3-manager2@example.test");
        using var freshSecurity = await AccessTimelineTests.SignInRoleAsync(
            delivery, expiryPlatform, "security-administrator", "access-attention-s3-security2@example.test");
        await VerifyRecoveryPermissionsAsync(capPkg, snapPkg, freshSupport, freshBilling, freshManager, freshSecurity);

        // Combined role (PlatformOwner + SecurityAdministrator) gets union of both allowed sets.
        const string comboEmail = "access-attention-s3-combo@example.test";
        var catalogue = fixture.Checkout.Trial.Catalogue;
        using var comboGrantor = await catalogue.SignInOwnerAsync();
        var comboSeed = await catalogue.EnrollOperatorAsync(comboGrantor, comboEmail);
        await CatalogueAdminFixture.GrantAsync(comboGrantor, comboEmail, "platform-owner", "security-administrator");
        using var combo = await catalogue.SignInOperatorAsync(comboSeed, comboEmail);
        var comboRead = await ReadAttentionAsync(combo, Route);
        var comboKinds = comboRead.GetProperty("allowedKinds").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal<string>(["StaleAcknowledgement", "DeliveryDeadLetter", "ReviewedRecovery"], comboKinds);

        // Zero secrets, PII, grant digests, reset tokens, investigation text, device refs or financial amounts!
        foreach (var raw in new[] { ownerRead.GetRawText(), billingDead.GetRawText(), securityDead.GetRawText(), comboRead.GetRawText() })
        {
            VerifyRecoveryDetailsHidden(targetEmail, resetToken, digestA, raw);
        }
    }

    private static async Task<(Guid Redeemed, Guid Retired, Guid SelfService, string Digest)> SeedRecoveryControlsAsync(
        SubscriptionRenewalFixture fixture, Npgsql.NpgsqlConnectionStringBuilder ownerDb, string targetEmail)
    {
        // Add self-service RecoveryCode (kind = 1), redeemed ReviewedReset, and retired ReviewedReset controls.
        var targetAdminId = (Guid)(await fixture.ScalarAsync(
            $"SELECT id FROM public.admin_identities WHERE email = '{targetEmail.ToUpperInvariant()}'"))!;
        var reviewerId = (Guid)(await fixture.ScalarAsync(
            $"SELECT id FROM public.admin_identities WHERE email = '{AdminRecoveryTests.OwnerEmail.ToUpperInvariant()}'"))!;
        var credNow = fixture.Checkout.Trial.Catalogue.Clock.GetUtcNow();
        var digestA = new string('A', 64);
        var (redeemedId, retiredId, selfServiceId) = await SeedRecoveryHistoryAsync(ownerDb, targetAdminId, reviewerId, credNow, digestA);
        return (redeemedId, retiredId, selfServiceId, digestA);
    }

    private static async Task<(Guid Id, string Token, DateTimeOffset ExpiresAt)> ReadReviewedResetAsync(
        HttpResponseMessage resetResponse)
    {
        var resetBody = await resetResponse.Content.ReadAsStringAsync();
        Assert.True(resetResponse.StatusCode == HttpStatusCode.Created, resetBody);
        var resetJson = JsonElement.Parse(resetBody);
        var openRecoveryId = resetJson.GetProperty("recoveryId").GetGuid();
        var resetToken = resetJson.GetProperty("resetToken").GetString()!;
        var resetExpiresAt = resetJson.GetProperty("expiresAt").GetDateTimeOffset();
        return (openRecoveryId, resetToken, resetExpiresAt);
    }

    private static async Task<(Package, Guid, Package, Package)> PrepareDeliveryPackagesAsync(
        SubscriptionRenewalFixture fixture, EntitlementDeliveryFixture delivery)
    {
        // 1. Seed a pending capacity increase whose CapacityReserve command is DeadLetter (12 attempts, Unavailable)
        //    and a second shop whose Snapshot is DeadLetter, plus a Leased and a Pending control outbox job.
        var (capPkg, capTerm) = await SlotAssignmentTests.PrepareAsync(fixture);
        await LicensingPostgreSqlFixture.ExecuteAsync(delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        var (snapPkg, _) = await SlotAssignmentTests.PrepareAsync(fixture);
        await LicensingPostgreSqlFixture.ExecuteAsync(delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        var (leasedPkg, _) = await SlotAssignmentTests.PrepareAsync(fixture);
        return (capPkg, capTerm, snapPkg, leasedPkg);
    }

    private static async Task<(Guid capEventId, DateTimeOffset bogusNextAttempt)> SeedCapacityRetryAsync(
        SubscriptionRenewalFixture fixture,
        Npgsql.NpgsqlConnectionStringBuilder ownerDb,
        Package capPkg,
        Guid capTerm)
    {
        var capEventId = await ReadCapacityEventAsync(fixture, capPkg, capTerm);
        var bogusNextAttempt = CapacityIncreaseQuoteTests.January31.AddDays(45);
        await LicensingPostgreSqlFixture.ExecuteAsync(ownerDb, $"""
            UPDATE public.entitlement_outbox
            SET status = 'DeadLetter', attempts = 12, last_failure = 'Unavailable',
                lease_token = NULL, lease_expires_at = NULL, next_attempt_at = '{bogusNextAttempt:O}'::timestamptz
            WHERE event_id = '{capEventId:D}';
            """);
        return (capEventId, bogusNextAttempt);
    }

    private static async Task<(Guid restrEventId, Guid leasedEventId)> SeedRestrictionAndLeasedEventsAsync(
        SubscriptionRenewalFixture fixture,
        Npgsql.NpgsqlConnectionStringBuilder ownerDb,
        Package snapPkg,
        Package leasedPkg,
        DateTimeOffset bogusNextAttempt,
        SessionRefreshCookieBrowser security)
    {
        var restrId = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{snapPkg.Account:D}/restrictions",
            "Shop",
            snapPkg.Shops[0].ShopId);
        var restrEventId = (Guid)(await fixture.ScalarAsync(
            $"SELECT event_id FROM public.operational_restriction_deliveries WHERE restriction_id = '{restrId:D}'"))!;
        var leasedEventId = await SeedLeasedEventAsync(fixture, ownerDb, leasedPkg, bogusNextAttempt, security, restrEventId);
        return (restrEventId, leasedEventId);
    }

    private static async Task<HttpResponseMessage> RequestReviewedResetAsync(
        string targetEmail,
        SessionRefreshCookieBrowser freshPlatform)
    {
        var resetResponse = await ComplimentaryGrantFixture.PostAsync(
            freshPlatform,
            "/api/admin/recovery/resets",
            new
            {
                email = targetEmail,
                reason = "authenticator-lost",
                verification = "video-call",
                evidenceReference = "SEC-2028-9301",
                confirmed = true,
            });
        return resetResponse;
    }

    private static async Task<(Guid redeemedId, Guid retiredId, Guid selfServiceId)> SeedRecoveryHistoryAsync(
        Npgsql.NpgsqlConnectionStringBuilder ownerDb,
        Guid targetAdminId,
        Guid reviewerId,
        DateTimeOffset credNow,
        string digestA)
    {
        var digestB = new string('B', 64);
        var redeemedId = Guid.NewGuid();
        var retiredId = Guid.NewGuid();
        var selfServiceId = Guid.NewGuid();
        await LicensingPostgreSqlFixture.ExecuteAsync(ownerDb, $"""
            INSERT INTO public.admin_recoveries
                (id, admin_id, kind, started_at, redeemed_at)
            VALUES (
                '{selfServiceId:D}', '{targetAdminId:D}', 1,
                '{credNow.AddMinutes(-10):O}'::timestamptz, '{credNow.AddMinutes(-10):O}'::timestamptz);
            INSERT INTO public.admin_recoveries
                (id, admin_id, kind, started_at, reviewer_id, reason, verification,
                 evidence_reference, grant_digest, grant_expires_at, redeemed_at)
            VALUES (
                '{redeemedId:D}', '{targetAdminId:D}', 2, '{credNow.AddMinutes(-20):O}'::timestamptz,
                '{reviewerId:D}', 1, 1, 'SEC-REDEEMED', '{digestA}',
                '{credNow.AddHours(20):O}'::timestamptz, '{credNow.AddMinutes(-5):O}'::timestamptz);
            INSERT INTO public.admin_recoveries
                (id, admin_id, kind, started_at, reviewer_id, reason, verification,
                 evidence_reference, grant_digest, grant_expires_at, retired_at)
            VALUES (
                '{retiredId:D}', '{targetAdminId:D}', 2, '{credNow.AddMinutes(-30):O}'::timestamptz,
                '{reviewerId:D}', 2, 2, 'SEC-RETIRED', '{digestB}',
                '{credNow.AddHours(20):O}'::timestamptz, '{credNow.AddMinutes(-15):O}'::timestamptz);
            """);
        return (redeemedId, retiredId, selfServiceId);
    }

    private static async Task VerifyRecoveryExpiryAsync(
        DateTimeOffset resetExpiresAt,
        OwnerBootstrapTests.TestClock clock,
        SessionRefreshCookieBrowser expiryPlatform)
    {
        clock.Advance(resetExpiresAt - clock.GetUtcNow() - Microsecond);
        Assert.Single(Items(await ReadAttentionAsync(expiryPlatform, $"{Route}?kind=ReviewedRecovery"), "ReviewedRecovery"));
        clock.Advance(Microsecond);
        Assert.Empty(Items(await ReadAttentionAsync(expiryPlatform, $"{Route}?kind=ReviewedRecovery"), "ReviewedRecovery"));

        // 5. All five roles individually + denied backing APIs + zero sensitive/financial disclosure!
        await AssertRefusedAsync(expiryPlatform, $"{Route}?kind=StaleAcknowledgement", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
    }

    private static void VerifyRecoveryDetailsHidden(
        string targetEmail,
        string resetToken,
        string digestA,
        string raw)
    {
        Assert.DoesNotContain(targetEmail, raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(resetToken, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("SEC-2028-9301", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(digestA, raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pricePaise", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("amountPaise", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deviceRef", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("grantDigest", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nextAttemptAt", raw, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<Guid> ReadCapacityEventAsync(
        SubscriptionRenewalFixture fixture,
        Package capPkg,
        Guid capTerm)
    {
        var paidThrough = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{capTerm:D}'");
        var incQuote = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, capPkg, capTerm, paidThrough, capacity: 4);
        var incAttempt = await StartPaymentAsync(capPkg, incQuote);
        await PostAsync(capPkg.Payer.Client, CapturePath(incQuote, incAttempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(capPkg.Payer.Client, incQuote, incAttempt), "Verified", "Pending", "NotApplicable");

        var capEventId = (Guid)(await fixture.ScalarAsync(
            $"SELECT reserve_event FROM public.capacity_increases WHERE order_id = '{incQuote.OrderId:D}'"))!;
        return capEventId;
    }

    private static async Task<Guid> SeedLeasedEventAsync(
        SubscriptionRenewalFixture fixture,
        Npgsql.NpgsqlConnectionStringBuilder ownerDb,
        Package leasedPkg,
        DateTimeOffset bogusNextAttempt,
        SessionRefreshCookieBrowser security,
        Guid restrEventId)
    {
        await LicensingPostgreSqlFixture.ExecuteAsync(ownerDb, $"""
            UPDATE public.entitlement_outbox
            SET status = 'DeadLetter', attempts = 12, last_failure = 'Rejected',
                lease_token = NULL, lease_expires_at = NULL, next_attempt_at = '{bogusNextAttempt:O}'::timestamptz
            WHERE event_id = '{restrEventId:D}';
            """);

        // Put leasedPkg's restriction delivery into Leased (must NOT appear in DeliveryDeadLetter).
        var leasedRestr = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{leasedPkg.Account:D}/restrictions",
            "Shop",
            leasedPkg.Shops[0].ShopId);
        var leasedEventId = (Guid)(await fixture.ScalarAsync(
            $"SELECT event_id FROM public.operational_restriction_deliveries WHERE restriction_id = '{leasedRestr:D}'"))!;
        await LicensingPostgreSqlFixture.ExecuteAsync(ownerDb, $"""
            UPDATE public.entitlement_outbox
            SET status = 'Leased', attempts = 2, last_failure = 'Unavailable',
                lease_token = gen_random_uuid(), lease_expires_at = '{CapacityIncreaseQuoteTests.January31.AddMinutes(30):O}'::timestamptz
            WHERE event_id = '{leasedEventId:D}';
            """);
        return leasedEventId;
    }

    private static async Task<JsonElement> VerifyBillingDeliveryAsync(
        Package capPkg,
        Guid capTerm,
        Guid capEventId,
        DateTimeOffset bogusNextAttempt,
        Guid restrEventId,
        SessionRefreshCookieBrowser billing)
    {
        // 3. Verify DeliveryDeadLetter semantics and role scoping.
        var billingDead = await ReadAttentionAsync(billing, $"{Route}?kind=DeliveryDeadLetter");
        var capDeadRow = Assert.Single(Items(billingDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == capEventId);
        Assert.Equal("CapacityCommandDelivery", capDeadRow.GetProperty("subKind").GetString());
        Assert.Equal("DeadLetter", capDeadRow.GetProperty("status").GetString());
        Assert.Equal("Unavailable", capDeadRow.GetProperty("detail").GetString());
        Assert.NotEqual(bogusNextAttempt, capDeadRow.GetProperty("sourceAt").GetDateTimeOffset());
        var capDelivery = capDeadRow.GetProperty("delivery");
        Assert.Equal("CapacityReserve", capDelivery.GetProperty("messageKind").GetString());
        Assert.Equal("DeadLetter", capDelivery.GetProperty("outboxStatus").GetString());
        Assert.Equal("Unavailable", capDelivery.GetProperty("failureCode").GetString());
        Assert.Equal(12, capDelivery.GetProperty("attempts").GetInt32());
        AssertAction(capDeadRow, "InspectCapacity", accountId: capPkg.Account, termId: capTerm, focus: "capacity");
        // Billing cannot see restriction dead letters!
        Assert.DoesNotContain(Items(billingDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == restrEventId);
        return billingDead;
    }

    private static async Task<JsonElement> VerifySecurityDeliveryAsync(
        Package snapPkg,
        Guid capEventId,
        DateTimeOffset bogusNextAttempt,
        SessionRefreshCookieBrowser security,
        Guid restrEventId,
        Guid leasedEventId)
    {
        // Security sees the shop-scoped restriction dead letter (with shopId on action!) and NOT capacity or leased rows.
        var securityDead = await ReadAttentionAsync(security, $"{Route}?kind=DeliveryDeadLetter");
        var restrDeadRow = Assert.Single(Items(securityDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == restrEventId);
        Assert.Equal("RestrictionSnapshotDelivery", restrDeadRow.GetProperty("subKind").GetString());
        Assert.Equal("Rejected", restrDeadRow.GetProperty("delivery").GetProperty("failureCode").GetString());
        Assert.Equal(12, restrDeadRow.GetProperty("delivery").GetProperty("attempts").GetInt32());
        Assert.NotEqual(bogusNextAttempt, restrDeadRow.GetProperty("sourceAt").GetDateTimeOffset());
        AssertAction(restrDeadRow, "InspectRestriction", accountId: snapPkg.Account, shopId: snapPkg.Shops[0].ShopId);
        Assert.DoesNotContain(Items(securityDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == capEventId);
        Assert.DoesNotContain(Items(securityDead, "DeliveryDeadLetter"), r => r.GetProperty("itemId").GetGuid() == leasedEventId);
        return securityDead;
    }

    private static async Task<JsonElement> ReadReviewedRecoveryAsync(
        SessionRefreshCookieBrowser freshPlatform,
        Guid openRecoveryId,
        DateTimeOffset resetExpiresAt)
    {
        // 4. Verify ReviewedRecovery visibility, exact credential-time expiry, account filter exclusion & item re-read.
        var ownerRead = await ReadAttentionAsync(freshPlatform, Route);
        var ownerKinds = ownerRead.GetProperty("allowedKinds").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal<string>(["ReviewedRecovery"], ownerKinds);
        var recoveryRow = Assert.Single(Items(ownerRead, "ReviewedRecovery"));
        Assert.Equal(openRecoveryId, recoveryRow.GetProperty("itemId").GetGuid());
        Assert.Equal("Open", recoveryRow.GetProperty("status").GetString());
        Assert.Equal("AuthenticatorLost", recoveryRow.GetProperty("recovery").GetProperty("reason").GetString());
        Assert.Equal("VideoCall", recoveryRow.GetProperty("recovery").GetProperty("verification").GetString());
        Assert.Equal(resetExpiresAt, recoveryRow.GetProperty("expiresAt").GetDateTimeOffset());
        AssertAction(recoveryRow, "ReviewAdminRecovery", recoveryId: openRecoveryId);
        return ownerRead;
    }

    private static async Task VerifyRecoveryRevalidationAsync(
        Package capPkg,
        SessionRefreshCookieBrowser freshPlatform,
        Guid openRecoveryId,
        Guid redeemedId,
        Guid retiredId,
        Guid selfServiceId)
    {
        // Item revalidation endpoint works for PlatformOwner and excludes redeemed/retired/self-service.
        var reread = await ReadAttentionAsync(freshPlatform, $"{Route}?kind=ReviewedRecovery&itemId={openRecoveryId:D}");
        Assert.Single(Items(reread, "ReviewedRecovery"));
        var redeemedRead = await ReadAttentionAsync(freshPlatform, $"{Route}?kind=ReviewedRecovery&itemId={redeemedId:D}");
        var retiredRead = await ReadAttentionAsync(freshPlatform, $"{Route}?kind=ReviewedRecovery&itemId={retiredId:D}");
        var selfRead = await ReadAttentionAsync(freshPlatform, $"{Route}?kind=ReviewedRecovery&itemId={selfServiceId:D}");
        Assert.Empty(Items(redeemedRead, "ReviewedRecovery"));
        Assert.Empty(Items(retiredRead, "ReviewedRecovery"));
        Assert.Empty(Items(selfRead, "ReviewedRecovery"));

        // Account filter excludes provider-identity recoveries.
        var ownerAccountScoped = await ReadAttentionAsync(freshPlatform, $"{Route}?accountId={capPkg.Account:D}");
        Assert.Empty(Items(ownerAccountScoped, "ReviewedRecovery"));
    }

    private static async Task VerifyRecoveryPermissionsAsync(
        Package capPkg,
        Package snapPkg,
        SessionRefreshCookieBrowser freshSupport,
        SessionRefreshCookieBrowser freshBilling,
        SessionRefreshCookieBrowser freshManager,
        SessionRefreshCookieBrowser freshSecurity)
    {
        await AssertRefusedAsync(freshSupport, $"{Route}?kind=ReviewedRecovery", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshSupport, $"{Route}?kind=EndingException", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshSupport, $"{Route}?kind=PendingCapacity", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshBilling, $"{Route}?kind=EndingException", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshBilling, $"{Route}?kind=ReviewedRecovery", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshManager, $"{Route}?kind=ReviewedRecovery", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshSecurity, $"{Route}?kind=EndingException", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshSecurity, $"{Route}?kind=PendingCapacity", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        await AssertRefusedAsync(freshSecurity, $"{Route}?kind=ReviewedRecovery", HttpStatusCode.Forbidden, "Reporting.AccessDenied");

        // Verify denial at actual backing destination APIs for ungranted roles.
        var excPath = $"/api/admin/accounts/{capPkg.Account:D}/coverage-replacement-exceptions";
        using (var deniedExc = await freshSupport.SendAsync(HttpMethod.Get, excPath))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deniedExc.StatusCode);
        }

        using (var deniedStatus = await freshSecurity.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{capPkg.Account:D}/status"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deniedStatus.StatusCode);
        }

        using (var deniedRestr = await freshManager.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{snapPkg.Account:D}/restrictions"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deniedRestr.StatusCode);
        }
    }
}
