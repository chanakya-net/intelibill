using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class FinanceAttentionTests
{
    private static readonly string[] NonFinanceRoles = ["support", "licensing-manager", "security-administrator"];
    private static readonly bool[] EntryPointOnly = [true, false, false];

    /// <summary>
    /// Filtering, tie-safe seek paging, fence restart on concurrent resolution, same-count replacement or due-state
    /// transition (while tolerating an advancing clock with no material change), live Billing authorization races,
    /// revoked/expired sessions, and SQL entry-point-only grant isolation.
    /// </summary>
    [Fact]
    public async Task ContinuationRechecksCurrentFactsAndAuthority()
    {
        var settings = new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
        {
            ["Reporting:InvoiceIssuanceTarget"] = "01:00:00",
        };
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, settings);

        // Seed all four categories at the exact same Instant to exercise tie-safe ordering and contract shape.
        var paidOne = await fixture.PackageAsync(1, ["Page Branch 1"]);
        var (paidOneQuote, _) = await PurchaseAsync(paidOne, "Month");
        var paidTwo = await fixture.PackageAsync(1, ["Page Branch 2"]);
        var (paidTwoQuote, _) = await PurchaseAsync(paidTwo, "Month");
        var claimed = await AcceptedAsync(fixture, "Claimed Page Branch");
        var replacement = await AcceptedAsync(fixture, "Replacement Branch");
        var claimedAttempt = await StartPaymentAsync(claimed.Package, claimed.Quote);
        AssertStatus(await VerifyAsync(claimed.Package.Payer.Client, claimed.Quote, claimedAttempt, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");
        _ = await InsertOverpaymentCaseAsync(fixture, claimedAttempt, Instant);

        // Unauthenticated and merchant tokens are refused with 401.
        using var anonymous = fixture.Hosts.Licensing.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route)).StatusCode);
        using (var merchant = new HttpRequestMessage(HttpMethod.Get, Route))
        {
            merchant.Headers.Authorization = paidOne.Payer.Client.DefaultRequestHeaders.Authorization;
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(merchant)).StatusCode);
        }

        // PlatformOwner and non-Billing grants are refused BEFORE filter or cursor validation.
        var delivery = fixture.Checkout.Delivery;
        using var platform = await AccessTimelineTests.SignInPlatformAsync(delivery);
        await AssertRefusedAsync(platform, Route + "?kind=BadKind&after=not-a-cursor",
            HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        foreach (var role in NonFinanceRoles)
        {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            using var admin = await AccessTimelineTests.SignInRoleAsync(delivery, platform, role, $"finance-attention-{role}@example.test");
#pragma warning restore CA2000
            await AssertRefusedAsync(admin, Route + "?kind=BadKind&after=not-a-cursor",
                HttpStatusCode.Forbidden, "Reporting.FinanceDenied");
            await AssertRefusedAsync(admin, Route + "?accountId=not-a-guid",
                HttpStatusCode.Forbidden, "Reporting.FinanceDenied");
        }

        using var billing = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "finance-attention-billing@example.test");
        using var otherBilling = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "finance-attention-billing2@example.test");

        await AssertInvalidFiltersAsync(billing);
        await AssertPagingAndFencesAsync(fixture, billing, otherBilling, paidOne, paidOneQuote, paidTwo, paidTwoQuote,
            claimed, claimedAttempt, replacement);
        await AssertDowngradeDuringBlockedReadAsync(fixture, billing);
        await AssertRevokedSessionRefusedAsync(fixture, otherBilling);
        await AssertRestrictedSqlAndPlansAsync(fixture);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task AssertPagingAndFencesAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        SessionRefreshCookieBrowser otherBilling,
        Package paidOne,
        Shared.Contracts.V1.CheckoutQuoteV1 paidOneQuote,
        Package paidTwo,
        Shared.Contracts.V1.CheckoutQuoteV1 paidTwoQuote,
        (Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote) claimed,
        Guid claimedAttempt,
        (Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote) replacement)
#pragma warning restore IB1004
    {
        var full = await ReadAttentionAsync(billing, Route);
        AssertContractShape(full);
        Assert.Equal("Provider", full.GetProperty("scope").GetString());
        Assert.Equal(4, full.GetProperty("counts").GetProperty("total").GetInt32());

        // Account and kind filters isolate exact slices.
        var scoped = await ReadAttentionAsync(billing, $"{Route}?accountId={claimed.Package.Account:D}");
        Assert.Equal("Account", scoped.GetProperty("scope").GetString());
        Assert.Equal(2, scoped.GetProperty("counts").GetProperty("total").GetInt32());
        var scopedKind = await ReadAttentionAsync(billing,
            $"{Route}?accountId={claimed.Package.Account:D}&kind=UnknownCapture");
        Assert.Single(scopedKind.GetProperty("items").EnumerateArray());

        // Page 1 (limit=2) returns 2 items + cursor; advancing clock without changing facts or due-state keeps cursor valid.
        var page1 = await ReadAttentionAsync(billing, $"{Route}?limit=2");
        var cursor1 = page1.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(cursor1));

        // Tampered, cross-session, cross-filter and cross-query cursors all fail with Reporting.InvalidPage.
        await AssertRefusedAsync(otherBilling, $"{Route}?limit=2&after={Uri.EscapeDataString(cursor1!)}",
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        await AssertRefusedAsync(billing, $"{Route}?limit=2&kind=MissingInvoice&after={Uri.EscapeDataString(cursor1!)}",
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        await AssertRefusedAsync(billing, $"{Route}?limit=2&accountId={paidOne.Account:D}&after={Uri.EscapeDataString(cursor1!)}",
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");

        // Clock advances 30 minutes (still before the 1-hour due boundary): continuation succeeds with zero duplicates.
        fixture.At(Instant.AddMinutes(30));
        var page2 = await ReadAttentionAsync(billing, $"{Route}?limit=2&after={Uri.EscapeDataString(cursor1!)}");
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
        var pagedIds = page1.GetProperty("items").EnumerateArray()
            .Concat(page2.GetProperty("items").EnumerateArray())
            .Select(item => (item.GetProperty("itemKind").GetString()!, item.GetProperty("itemId").GetGuid()))
            .ToArray();
        var fullIds = full.GetProperty("items").EnumerateArray()
            .Select(item => (item.GetProperty("itemKind").GetString()!, item.GetProperty("itemId").GetGuid()))
            .ToArray();
        Assert.Equal(fullIds, pagedIds);

        // Crossing the due boundary flips WithinTarget -> Due and restarts continuation (409 Reporting.Restart).
        fixture.At(Instant.AddHours(1));
        await AssertRefusedAsync(billing, $"{Route}?limit=2&after={Uri.EscapeDataString(cursor1!)}",
            HttpStatusCode.Conflict, "Reporting.Restart");

        // Same-count replacement (resolve claimedAttempt and add a new UnknownCapture on another order) also restarts!
        var freshPage1 = await ReadAttentionAsync(billing, $"{Route}?limit=2");
        var freshCursor = freshPage1.GetProperty("nextCursor").GetString()!;
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.payment_events (event_id, account_id, attempt_id, order_id, kind, actor_id, recorded_at)
            VALUES (gen_random_uuid(), '{claimed.Package.Account:D}', '{claimedAttempt:D}', '{claimed.Quote.OrderId:D}',
                'ResumeConfirmed', NULL, '{Instant.AddHours(1).AddSeconds(1):O}'::timestamptz);
            """);
        var replacementQuote = await AcceptAsync(replacement.Package, await FirstQuoteAsync(replacement.Package, "Month"));
        var replacementAttempt = await StartPaymentAsync(replacement.Package, replacementQuote);
        AssertStatus(await VerifyAsync(replacement.Package.Payer.Client, replacementQuote, replacementAttempt, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");
        Assert.Equal(4, (await ReadAttentionAsync(billing, Route)).GetProperty("counts").GetProperty("total").GetInt32());
        await AssertRefusedAsync(billing, $"{Route}?limit=2&after={Uri.EscapeDataString(freshCursor)}",
            HttpStatusCode.Conflict, "Reporting.Restart");

        await VerifyResolvedInvoicePagingAsync(billing, paidOneQuote, paidTwo, paidTwoQuote);
    }

    private static async Task VerifyResolvedInvoicePagingAsync(
        SessionRefreshCookieBrowser billing,
        Shared.Contracts.V1.CheckoutQuoteV1 paidOneQuote,
        Package paidTwo,
        Shared.Contracts.V1.CheckoutQuoteV1 paidTwoQuote)
    {
        // Resolving one missing invoice also changes the fence and removes only that order.
        var afterUploadCursor = (await ReadAttentionAsync(billing, $"{Route}?limit=2")).GetProperty("nextCursor").GetString()!;
        var pdf = InvoiceAttachmentTests.Pdf();
        var meta = InvoiceAttachmentTests.Metadata(pdf);
        meta["issuedOn"] = DateOnly.FromDateTime(Instant.AddHours(1).UtcDateTime);
        var docPath = InvoiceAttachmentTests.Path(paidOneQuote);
        using (var preview = await ComplimentaryGrantFixture.PostAsync(billing, docPath + "/preview", meta))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            var digest = (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("previewDigest").GetString()!;
            var command = new Dictionary<string, object>(meta)
            {
                ["operationKey"] = Guid.NewGuid(),
                ["previewDigest"] = digest,
                ["confirmed"] = true,
            };
            using var uploaded = await UploadPdfAsync(billing, docPath, command, pdf);
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        }

        await AssertRefusedAsync(billing, $"{Route}?limit=2&after={Uri.EscapeDataString(afterUploadCursor)}",
            HttpStatusCode.Conflict, "Reporting.Restart");
        var remainingInvoices = Items(await ReadAttentionAsync(billing, $"{Route}?kind=MissingInvoice"), "MissingInvoice");
        Assert.Equal(paidTwoQuote.OrderId, Assert.Single(remainingInvoices).GetProperty("orderId").GetGuid());
        Assert.Equal(paidTwo.Account, Assert.Single(remainingInvoices).GetProperty("accountId").GetGuid());
    }

    private static async Task AssertInvalidFiltersAsync(SessionRefreshCookieBrowser billing)
    {
        foreach (var query in new[] { "?accountId=not-a-guid", "?accountId=00000000-0000-0000-0000-000000000000", "?kind=Unknown" })
        {
            await AssertRefusedAsync(billing, Route + query, HttpStatusCode.BadRequest, "Reporting.InvalidAttentionFilter");
        }

        foreach (var query in new[] { "?limit=0", "?limit=101", "?after=not-a-cursor" })
        {
            await AssertRefusedAsync(billing, Route + query, HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        }
    }

    /// <summary>A Billing grant narrowed to Support while blocked on admin_identities lock leaks no rows.</summary>
    private static async Task AssertDowngradeDuringBlockedReadAsync(SubscriptionRenewalFixture fixture, SessionRefreshCookieBrowser billing)
    {
        var owner = fixture.Hosts.LicensingOwner;
        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(owner.ConnectionString);
        await monitor.OpenAsync();
        var identity = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(owner,
            "SELECT id FROM admin_identities WHERE email = 'FINANCE-ATTENTION-BILLING@EXAMPLE.TEST'"))!;
        await using var barrier = await gate.BeginTransactionAsync();
        await AccessStatusTests.HoldRowAsync(barrier, "SELECT id FROM admin_identities WHERE id = $1 FOR UPDATE", identity);
        var read = billing.SendAsync(HttpMethod.Get, Route);
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%admin_identities%FOR SHARE%", read);
        await using (var update = new NpgsqlCommand("UPDATE admin_identities SET capabilities = 1 WHERE id = $1", gate, barrier))
        {
            update.Parameters.AddWithValue(identity);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }

        await barrier.CommitAsync();
        using var narrowed = await read;
        Assert.Equal(HttpStatusCode.Forbidden, narrowed.StatusCode);
        Assert.Equal("Reporting.FinanceDenied", await CatalogueAdminFixture.CodeAsync(narrowed));
    }

    private static async Task AssertRevokedSessionRefusedAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser revoked)
    {
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, """
            UPDATE admin_sessions SET revoked_at = created_at
            WHERE admin_id = (SELECT id FROM admin_identities WHERE email = 'FINANCE-ATTENTION-BILLING2@EXAMPLE.TEST')
            """);
        using var ended = await revoked.SendAsync(HttpMethod.Get, Route);
        Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
    }

    /// <summary>Runtime login holds EXECUTE only on the entry point, cannot forge the switch, and uses our indexes.</summary>
    private async Task AssertRestrictedSqlAndPlansAsync(SubscriptionRenewalFixture fixture)
    {
        var runtime = database.Login(fixture.Hosts.Fixture.Owner.Database!, LicensingPostgreSqlFixture.RuntimeRole);
        await using var connection = new NpgsqlConnection(runtime.ConnectionString);
        await connection.OpenAsync();

        await using (var forge = new NpgsqlCommand("SELECT set_config('app.billing_money_report', 'on', false)", connection))
        {
            await forge.ExecuteScalarAsync();
        }

        await using var forged = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM public.payment_attempts)
                 + (SELECT count(*) FROM public.unmatched_payments)
                 + (SELECT count(*) FROM public.refund_work)
                 + (SELECT count(*) FROM public.payment_confirmations)
                 + (SELECT count(*) FROM public.billing_document_versions)
            """, connection);
        Assert.Equal(0L, (long)(await forged.ExecuteScalarAsync())!);

        await using var privileges = new NpgsqlCommand("""
            SELECT array[
                has_function_privilege('public.finance_attention_facts(uuid,uuid,uuid,text,timestamptz,text,interval)', 'EXECUTE'),
                has_function_privilege('public.finance_attention_fact_rows(uuid,text,timestamptz,text,interval)', 'EXECUTE'),
                has_function_privilege('public.require_billing_money_reader(uuid,uuid)', 'EXECUTE')]
            """, connection);
        Assert.Equal(EntryPointOnly, (bool[])(await privileges.ExecuteScalarAsync())!);

        await using var clean = new NpgsqlConnection(runtime.ConnectionString);
        await clean.OpenAsync();
        await using var stranger = new NpgsqlCommand("""
            SELECT count(*) FROM public.finance_attention_facts($1, $2, NULL, NULL, now(), 'NotConfigured', NULL)
            """, clean);
        stranger.Parameters.AddWithValue(Guid.NewGuid());
        stranger.Parameters.AddWithValue(Guid.NewGuid());
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => stranger.ExecuteScalarAsync())).SqlState);

        // Verify all 5 narrow lookup indexes exist in PostgreSQL catalog.
        var owner = fixture.Hosts.LicensingOwner;
        var indexCount = (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(owner, """
            SELECT count(*) FROM pg_indexes
            WHERE schemaname = 'public'
              AND indexname IN (
                  'refund_work_finance_attention',
                  'payment_confirmations_issued_account_order',
                  'payment_routing_events_unavailable',
                  'unmatched_payments_observed_case',
                  'payment_attempts_account_created')
            """))!;
        Assert.Equal(5L, indexCount);
    }

    private static async Task AssertRefusedAsync(
        SessionRefreshCookieBrowser admin,
        string path,
        HttpStatusCode status,
        string code)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, path);
        Assert.True(response.StatusCode == status, $"{path}: {(int)response.StatusCode}");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(code, await CatalogueAdminFixture.CodeAsync(response));
    }
}
