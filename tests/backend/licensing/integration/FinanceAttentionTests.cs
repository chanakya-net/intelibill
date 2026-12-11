using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// FinanceAttention: finance attention queue over current unresolved P03/P06 facts. Real PostgreSQL, real merchant and licensing
/// APIs, the local payment simulator, local manual-receipt/refund/document fixtures and fixed clocks.
/// </summary>
public sealed partial class FinanceAttentionTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    internal static readonly DateTimeOffset Instant = RefundApprovalTests.Instant;
    internal const string Route = "/api/admin/attention/finance";

    /// <summary>
    /// Unknown captures track the original attempt: an attempt started without a session, an outstanding verification
    /// claim after the last proven resume, or an unresolved recorded routing failure. Authoritative verification,
    /// proven unpaid resume or restored routing clears that attempt; open, awaiting-payment and failed attempts stay out.
    /// </summary>
    [Fact]
    public async Task UnknownCaptureFollowsOriginalAttempt()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var open = await AcceptedAsync(fixture, "Open Branch");
        var awaiting = await AcceptedAsync(fixture, "Awaiting Branch");
        var awaitingAttempt = await StartPaymentAsync(awaiting.Package, awaiting.Quote);
        Assert.NotEqual(Guid.Empty, awaitingAttempt);

        var failed = await AcceptedAsync(fixture, "Failed Branch");
        var failedAttempt = await StartPaymentAsync(failed.Package, failed.Quote);
        await PostAsync(failed.Package.Payer.Client, CapturePath(failed.Quote, failedAttempt), new { outcome = "Failed" });
        AssertStatus(await VerifyAsync(failed.Package.Payer.Client, failed.Quote, failedAttempt),
            "Failed", "NotFulfilled", "NotApplicable");

        var claimed = await AcceptedAsync(fixture, "Claimed Branch");
        var claimedAttempt = await StartPaymentAsync(claimed.Package, claimed.Quote);
        AssertStatus(await VerifyAsync(claimed.Package.Payer.Client, claimed.Quote, claimedAttempt, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");

        foreach (var (candidate, state) in new[] { (failed, "Failed"), (claimed, "PendingVerification") })
        {
            var path = $"/api/billing/accounts/{candidate.Package.Account:D}/lookups/orders";
            using var history = await candidate.Package.Payer.Client.PostAsJsonAsync(path, new { state });
            Assert.Equal(HttpStatusCode.OK, history.StatusCode);
            var page = await history.Content.ReadFromJsonAsync<JsonElement>();
            var row = Assert.Single(page.GetProperty("items").EnumerateArray());
            Assert.Equal(state, row.GetProperty("state").GetString());
            Assert.Equal(candidate.Quote.OrderId, row.GetProperty("id").GetGuid());
        }

        await VerifyUnknownCaptureRoutingAsync(fixture, open, awaiting, failed, claimed, claimedAttempt);
    }

    private static async Task VerifyUnknownCaptureRoutingAsync(
        SubscriptionRenewalFixture fixture,
        (Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote) open,
        (Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote) awaiting,
        (Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote) failed,
        (Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote) claimed,
        Guid claimedAttempt)
    {
        var noSession = await AcceptedAsync(fixture, "No Session Branch");
        var noSessionAttempt = await StartPaymentAsync(noSession.Package, noSession.Quote);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            ALTER TABLE public.payment_attempt_sessions DISABLE TRIGGER retain_rows;
            DELETE FROM public.payment_attempt_sessions WHERE attempt_id = '{noSessionAttempt:D}';
            ALTER TABLE public.payment_attempt_sessions ENABLE TRIGGER retain_rows;
            """);

        var routing = await AcceptedAsync(fixture, "Routing Branch");
        var routingAttempt = await StartPaymentAsync(routing.Package, routing.Quote);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.payment_routing_events (account_id, attempt_id, kind, reason, recorded_at)
            VALUES ('{routing.Package.Account:D}', '{routingAttempt:D}', 'Unavailable', 'MissingProfile',
                '{Instant.AddSeconds(5):O}'::timestamptz);
            """);

        var control = await AcceptedAsync(fixture, "Control Branch");
        var controlAttempt = await StartPaymentAsync(control.Package, control.Quote);
        AssertStatus(await VerifyAsync(control.Package.Payer.Client, control.Quote, controlAttempt, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");

        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);
        var initial = await ReadAttentionAsync(billing, $"{Route}?kind=UnknownCapture");
        var rows = Items(initial, "UnknownCapture");
        Assert.Equal(4, rows.Length);
        AssertAction(SingleItem(rows, claimedAttempt), "InspectPayment", claimed.Package.Account, claimed.Quote.OrderId);
        Assert.Equal("VerificationPending", SingleItem(rows, claimedAttempt).GetProperty("status").GetString());
        Assert.Equal("SessionUnknown", SingleItem(rows, noSessionAttempt).GetProperty("status").GetString());
        Assert.Equal("RoutingUnavailable", SingleItem(rows, routingAttempt).GetProperty("status").GetString());
        Assert.Equal("MissingProfile", SingleItem(rows, routingAttempt).GetProperty("detail").GetString());
        Assert.DoesNotContain(rows, row => row.GetProperty("orderId").GetGuid() == open.Quote.OrderId);
        Assert.DoesNotContain(rows, row => row.GetProperty("orderId").GetGuid() == awaiting.Quote.OrderId);
        Assert.DoesNotContain(rows, row => row.GetProperty("orderId").GetGuid() == failed.Quote.OrderId);

        // Proven unpaid resume clears the claimed attempt; authoritative verification clears no-session after capture.
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.payment_events (event_id, account_id, attempt_id, order_id, kind, actor_id, recorded_at)
            VALUES (gen_random_uuid(), '{claimed.Package.Account:D}', '{claimedAttempt:D}', '{claimed.Quote.OrderId:D}',
                'ResumeConfirmed', NULL, '{Instant.AddSeconds(8):O}'::timestamptz);
            """);
        AssertStatus(await StatusAsync(claimed.Package.Payer.Client, claimed.Quote),
            "AwaitingPayment", "NotFulfilled", "NotApplicable");
        await CheckoutRecoveryTests.CaptureOriginalSessionAsync(fixture.Checkout, noSessionAttempt);
        AssertStatus(await VerifyAsync(noSession.Package.Payer.Client, noSession.Quote, noSessionAttempt),
            "Verified", "Fulfilled", "Applying");
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.payment_routing_events (account_id, attempt_id, kind, reason, recorded_at)
            VALUES ('{routing.Package.Account:D}', '{routingAttempt:D}', 'Restored', NULL,
                '{Instant.AddSeconds(10):O}'::timestamptz);
            """);

        var after = await ReadAttentionAsync(billing, $"{Route}?kind=UnknownCapture");
        var remaining = Items(after, "UnknownCapture");
        var only = Assert.Single(remaining);
        Assert.Equal(controlAttempt, only.GetProperty("itemId").GetGuid());
        Assert.Equal(control.Package.Account, only.GetProperty("accountId").GetGuid());
        Assert.Equal(control.Quote.OrderId, only.GetProperty("orderId").GetGuid());

        // Verified no-session attempt now has a confirmation and no accounting invoice, while source history stays intact.
        Assert.Equal(1L, await fixture.CountAsync("verified_payments", $"attempt_id = '{noSessionAttempt:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("payment_events",
            $"attempt_id = '{claimedAttempt:D}' AND kind = 'ResumeConfirmed'"));
        Assert.Equal(2L, await fixture.CountAsync("payment_routing_events", $"attempt_id = '{routingAttempt:D}'"));
    }

    internal static async Task<(Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote)> AcceptedAsync(
        SubscriptionRenewalFixture fixture,
        string shopName)
    {
        var package = await fixture.PackageAsync(1, [shopName]);
        return (package, await AcceptAsync(package, await FirstQuoteAsync(package, "Month")));
    }

    internal static async Task<JsonElement> ReadAttentionAsync(SessionRefreshCookieBrowser admin, string path = Route)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {body}");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return JsonElement.Parse(body);
    }

    internal static JsonElement[] Items(JsonElement response, string kind) =>
        [.. response.GetProperty("items").EnumerateArray().Where(row => row.GetProperty("itemKind").GetString() == kind)];

    internal static JsonElement SingleItem(JsonElement[] rows, Guid itemId) =>
        Assert.Single(rows, row => row.GetProperty("itemId").GetGuid() == itemId);

    internal static void AssertAction(JsonElement row, string kind, Guid accountId, Guid? orderId = null,
        Guid? caseId = null, Guid? refundRequestId = null)
    {
        var action = row.GetProperty("action");
        Assert.Equal(kind, action.GetProperty("kind").GetString());
        Assert.Equal(accountId, action.GetProperty("accountId").GetGuid());
        AssertOptionalGuid(action, "orderId", orderId);
        AssertOptionalGuid(action, "caseId", caseId);
        AssertOptionalGuid(action, "refundRequestId", refundRequestId);
    }

    private static void AssertOptionalGuid(JsonElement parent, string property, Guid? expected)
    {
        if (expected is null)
        {
            Assert.Equal(JsonValueKind.Null, parent.GetProperty(property).ValueKind);
            return;
        }

        Assert.Equal(expected.Value, parent.GetProperty(property).GetGuid());
    }
}
