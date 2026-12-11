using System.Net;
using System.Text.Json;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RefundApprovalTests
{
    [Fact]
    public async Task ApproveFullPermittedAmountOnAVerifiedManualReceipt()
    {
        await using var fixture = await StartAsync(database, ShopTrialFixture.Start, ManualPaymentTests.Settings);
        var purchase = await fixture.Checkout.AcceptedQuoteAsync(1);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        using var confirmed = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(purchase.Quote),
            ManualPaymentTests.Receipt(purchase.Quote, ShopTrialFixture.Start));
        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(purchase.Payer.Client, purchase.Account, purchase.Quote.OrderId);
        var package = new Package(purchase.Payer, purchase.Account, purchase.Shops, Guid.Empty);
        var request = await RequestRefundAsync(package, purchase.Quote.OrderId, confirmation, 6000L);

        var preview = await PreviewAsync(billing, package.Account, request, 6000L, "Preserve");
        Assert.Equal("Manual", preview.GetProperty("paymentSource").GetString());
        Assert.Equal("fixture-bank", preview.GetProperty("providerAccountId").GetString());
        var receipt = await ReadAsync(await ApproveAsync(billing, package.Account, request,
            Command(preview, 6000L, "Preserve")), HttpStatusCode.Created);

        Assert.Equal(6000L, receipt.GetProperty("approvedAmountPaise").GetInt64());
        Assert.Equal(6000L, receipt.GetProperty("requestedAmountPaise").GetInt64());
        Assert.Equal(6000L, receipt.GetProperty("remainingAfterPaise").GetInt64());
        Assert.Equal(1L, await fixture.CountAsync("refund_approvals", "manual_receipt_id IS NOT NULL AND attempt_id IS NULL"));
        // A manual payment has nothing to send: its decision is applied in the approval's own transaction.
        Assert.Equal(1L, await fixture.CountAsync("refund_applications"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications x", $"""
            x.disposition = 'Applied' AND x.decision_id = '{receipt.GetProperty("accessDecisionId").GetGuid():D}'
                AND x.observed_at = (SELECT d.decided_at FROM public.refund_access_decisions d
                    WHERE d.account_id = x.account_id AND d.decision_id = x.decision_id)
            """));
        Assert.Equal(0L, await fixture.CountAsync("refund_work"));
        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='Applied'"));
        Assert.Equal(0L, await fixture.CountAsync("refund_attempts"));
        Assert.Equal(0L, await fixture.CountAsync("refund_sends"));
        // The customer's own request still states what they asked for.
        Assert.Equal(1L, await fixture.CountAsync("refund_requests", "amount_paise = 6000"));
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments"));
        Assert.Equal(0L, await fixture.CountAsync("operational_restrictions"));
    }

    [Fact]
    public async Task ConcurrentApprovalsRespectOneVerifiedReceipt()
    {
        await using var fixture = await StartAsync(database, Instant);
        var package = await fixture.PackageAsync(1, ["Contended Shop"]);
        var (purchase, _) = await PurchaseAsync(package, "Month");
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(package.Payer.Client, package.Account, purchase.OrderId);
        var first = await RequestRefundAsync(package, purchase.OrderId, confirmation, 8000L);
        var second = await RequestRefundAsync(package, purchase.OrderId, confirmation, 7000L);
        var third = await RequestRefundAsync(package, purchase.OrderId, confirmation, 1L);
        var (alpha, beta) = await TwoSessionsAsync(fixture);
        using var sessions = new Disposables(alpha, beta);

        // Both operators review revision 0 of the same 12,000-paise receipt.
        var firstPreview = await PreviewAsync(alpha, package.Account, first, 8000L, "Preserve");
        var secondPreview = await PreviewAsync(beta, package.Account, second, 7000L, "Preserve");
        Assert.Equal(0L, secondPreview.GetProperty("receiptVersion").GetInt64());

        // A third, independent transaction holds the original payment's fence; the writers must wait behind it.
        Task<HttpResponseMessage> one, two;
        long blocked;
        await using (var holder = await HoldReceiptAsync(fixture, confirmation))
        {
            one = ApproveAsync(alpha, package.Account, first, Command(firstPreview, 8000L, "Preserve"));
            two = ApproveAsync(beta, package.Account, second, Command(secondPreview, 7000L, "Preserve"));
            blocked = await holder.WaitForBlockedAsync();
            Assert.True(blocked >= 1, "No approval waited behind the receipt lock.");
            Assert.Equal(0L, await fixture.CountAsync("refund_approvals"));
        }

        using var a = await one;
        using var b = await two;
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], new[] { a.StatusCode, b.StatusCode }.Order().ToArray());
        var (loserSession, loserRequest, loserAmount, loserResponse) = a.StatusCode == HttpStatusCode.Conflict
            ? (alpha, first, 8000L, a) : (beta, second, 7000L, b);
        Assert.Equal("Refund.PreviewStale", (await JsonDocument.ParseAsync(await loserResponse.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("code").GetString());
        Assert.Equal(1L, await fixture.CountAsync("refund_approvals"));

        // Refreshing does not help the loser: its amount no longer fits what the receipt has free.
        var remaining = 12000L - (loserAmount == 8000L ? 7000L : 8000L);
        await AssertCodeAsync(await TryPreviewAsync(loserSession, package.Account, loserRequest, loserAmount, "Preserve"),
            HttpStatusCode.Conflict, "Refund.AmountExceedsRemaining");
        await AssertCodeAsync(await TryPreviewAsync(loserSession, package.Account, loserRequest, remaining + 1, "Preserve"),
            HttpStatusCode.Conflict, "Refund.AmountExceedsRemaining");

        // The exact remainder can be exhausted; one more paisa on the same receipt is refused.
        var exact = await PreviewAsync(loserSession, package.Account, loserRequest, remaining, "Preserve");
        Assert.Equal(1L, exact.GetProperty("receiptVersion").GetInt64());
        Assert.Equal(0L, exact.GetProperty("proposedRemainingAmountPaise").GetInt64());
        var exhausted = await ReadAsync(await ApproveAsync(loserSession, package.Account, loserRequest,
            Command(exact, remaining, "Preserve")), HttpStatusCode.Created);
        Assert.Equal(0L, exhausted.GetProperty("remainingAfterPaise").GetInt64());
        await AssertCodeAsync(await TryPreviewAsync(alpha, package.Account, third, 1L, "Preserve"),
            HttpStatusCode.Conflict, "Refund.AmountExceedsRemaining");
        await AssertCodeAsync(await RefundRequestTests.PostRefundAsync(package.Payer.Client, package.Account,
                RefundRequestTests.RequestBody(purchase.OrderId, confirmation, 1L, "A new request after exhaustion")),
            HttpStatusCode.BadRequest, "Billing.RefundAmountInvalid");
        Assert.Equal(12000L, (decimal)(await fixture.ScalarAsync("SELECT sum(amount_paise) FROM public.refund_approvals"))!);
        await RecordAsync("concurrent-approvals", new
        {
            verifiedPaise = 12000,
            firstRequestedPaise = 8000,
            secondRequestedPaise = 7000,
            backendsBlockedByReceiptHolder = blocked,
            firstStatus = (int)a.StatusCode,
            secondStatus = (int)b.StatusCode,
            loserCode = "Refund.PreviewStale",
            loserAfterRefresh = "Refund.AmountExceedsRemaining",
            exactRemainderApprovedPaise = remaining,
            extraPaisaRefused = true,
            approvals = await fixture.CountAsync("refund_approvals"),
            reservedTotalPaise = 12000,
        });
    }

    [Fact]
    public async Task SeparateReceiptsKeepSeparateLimits()
    {
        await using var fixture = await StartAsync(database, Instant);
        var package = await fixture.PackageAsync(1, ["Renewing Shop"]);
        var (purchase, term) = await PurchaseAsync(package, "Month");
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(package.Payer.Client, package.Account, purchase.OrderId);
        var whole = await RequestRefundAsync(package, purchase.OrderId, confirmation, 12000L);
        var again = await RequestRefundAsync(package, purchase.OrderId, confirmation, 1L);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var full = await PreviewAsync(billing, package.Account, whole, 12000L, "Preserve");
        await ReadAsync(await ApproveAsync(billing, package.Account, whole, Command(full, 12000L, "Preserve")), HttpStatusCode.Created);

        // The renewal payment is a separate verified receipt: its own revision 0 and its own untouched limit.
        var (renewal, _) = await RenewAsync(package, term, "Month");
        var other = await RefundRequestTests.ConfirmationIdAsync(package.Payer.Client, package.Account, renewal.OrderId);
        var fresh = await RequestRefundAsync(package, renewal.OrderId, other, 12000L);
        var separate = await PreviewAsync(billing, package.Account, fresh, 12000L, "Preserve");
        Assert.Equal(12000L, separate.GetProperty("remainingAmountPaise").GetInt64());
        Assert.Equal(0L, separate.GetProperty("receiptVersion").GetInt64());
        // The exhausted first receipt stays exhausted.
        await AssertCodeAsync(await TryPreviewAsync(billing, package.Account, again, 1L, "Preserve"),
            HttpStatusCode.Conflict, "Refund.AmountExceedsRemaining");
    }

    /// <summary>Two independent live sessions of two different Billing operators.</summary>
    internal static async Task<(SessionRefreshCookieBrowser Alpha, SessionRefreshCookieBrowser Beta)> TwoSessionsAsync(
        SubscriptionRenewalFixture fixture)
    {
        var sessions = await BillingSessionsAsync(fixture, ManualPaymentTests.BillingEmail, "second.billing@example.test");
        return (sessions[0], sessions[1]);
    }

    /// <summary>Enrols every operator under one owner session, then signs each in (password + TOTP).</summary>
    internal static async Task<SessionRefreshCookieBrowser[]> BillingSessionsAsync(
        SubscriptionRenewalFixture fixture,
        params string[] emails)
    {
        var catalogue = fixture.Checkout.Trial.Catalogue;
        var seeds = new List<string>();
        using (var owner = await catalogue.SignInOwnerAsync())
        {
            foreach (var email in emails)
            {
                seeds.Add(await catalogue.EnrollOperatorAsync(owner, email));
                await CatalogueAdminFixture.GrantAsync(
                    owner,
                    email,
                    email.StartsWith("support", StringComparison.Ordinal) ? "support" : "billing");
            }
        }

        var sessions = new List<SessionRefreshCookieBrowser>();
        foreach (var (email, seed) in emails.Zip(seeds))
        {
            sessions.Add(await catalogue.SignInOperatorAsync(seed, email));
        }

        return [.. sessions];
    }

    internal static Task<ReceiptHold> HoldReceiptAsync(SubscriptionRenewalFixture fixture, Guid confirmation) =>
        HoldAsync(fixture, "SELECT public.lock_refund_receipt($1)", confirmation);

    /// <summary>Holds the billing account fence that an approval takes before the receipt lock.</summary>
    internal static Task<ReceiptHold> HoldAccountAsync(SubscriptionRenewalFixture fixture, Guid account) =>
        HoldAsync(fixture, "SELECT pg_advisory_xact_lock(hashtextextended('b' || $1::text, 0))", account);

    private static async Task<ReceiptHold> HoldAsync(SubscriptionRenewalFixture fixture, string lockSql, Guid key)
    {
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        var connection = new NpgsqlConnection(fixture.Hosts.LicensingOwner.ConnectionString);
#pragma warning restore CA2000
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var take = new NpgsqlCommand($"{lockSql}, pg_backend_pid()", connection, transaction);
        take.Parameters.AddWithValue(key);
        await using var reader = await take.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return new(fixture, connection, transaction, reader.GetInt32(1));
    }

    /// <summary>An open transaction holding one refund advisory lock until disposed.</summary>
    internal sealed class ReceiptHold(
        SubscriptionRenewalFixture fixture,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int pid)
        : IAsyncDisposable
    {
        /// <summary>Waits until at least <paramref name="expected"/> other backends are blocked by this holder.</summary>
        internal async Task<long> WaitForBlockedAsync(long expected = 1)
        {
            var blocked = 0L;
            for (var attempt = 0; attempt < 100; attempt++)
            {
                blocked = (long)(await fixture.ScalarAsync(
                    $"SELECT count(*) FROM pg_stat_activity WHERE {pid} = ANY(pg_blocking_pids(pid))"))!;
                if (blocked >= expected)
                {
                    return blocked;
                }

                await Task.Delay(20);
            }
            return blocked;
        }

        public async ValueTask DisposeAsync()
        {
            await transaction.RollbackAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    internal sealed class Disposables(params IDisposable[] items) : IDisposable
    {
        public void Dispose()
        {
            foreach (var item in items)
            {
                item.Dispose();
            }
        }
    }
}
