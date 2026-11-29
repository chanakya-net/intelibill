using System.Globalization;
using System.Net;
using System.Text.Json;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.P0308Fixture;
using static Intelibill.Licensing.Integration.Tests.P0609Tests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0709Tests
{
    private const long RequestedRefundPaise = 6000L;
    private const long ApprovedRefundPaise = 4500L;

    private sealed record FinanceFacts(
        Guid TargetAccount,
        Guid TargetOrderId,
        Guid ControlAccount,
        Guid ControlOrderId,
        Guid RefundRequestId,
        long PaidPaise,
        DateTimeOffset WindowFrom,
        DateTimeOffset WindowTo);

    [Fact]
    public async Task ConfirmedRefundReconcilesMoneyAndAttention()
    {
        var instant = P0705Tests.Instant;
        await using var fixture = await P0609Tests.StartAsync(database, instant);
        var target = await fixture.PackageAsync(3, ["Finance North", "Finance South", "Finance East"]);
        var (targetQuote, _) = await PurchaseAsync(target, "Month");
        var control = await fixture.PackageAsync(3, ["Control North", "Control South", "Control East"]);
        var (controlQuote, _) = await PurchaseAsync(control, "Month");
        Assert.Equal(targetQuote.AmountPaise, controlQuote.AmountPaise);
        await P0608Tests.DrainAsync(fixture);

        var confirmation = await P0608Tests.ConfirmationIdAsync(target.Payer.Client, target.Account, targetQuote.OrderId);
        var requestId = await RequestRefundAsync(target, targetQuote.OrderId, confirmation, RequestedRefundPaise);
        using var billing = await P0705Tests.SeededBillingAsync(fixture);
        var preview = await PreviewAsync(billing, target.Account, requestId, ApprovedRefundPaise, "Preserve");
        await ReadAsync(
            await ApproveAsync(billing, target.Account, requestId, Command(preview, ApprovedRefundPaise, "Preserve")),
            HttpStatusCode.Created);

        var requestPath = RequestPath(target.Account, requestId);
        fixture.At(instant.AddMinutes(1));
        using (var timeout = await P0212Fixture.PostAsync(billing, requestPath + "/simulator", new { outcome = "Timeout" }))
            Assert.Equal(HttpStatusCode.OK, timeout.StatusCode);
        await P0610Tests.PumpRefundsAsync(fixture);

        var facts = new FinanceFacts(
            target.Account,
            targetQuote.OrderId,
            control.Account,
            controlQuote.OrderId,
            requestId,
            targetQuote.AmountPaise,
            instant.AddDays(-1),
            instant.AddDays(1));
        await AssertBeforeConfirmationAsync(fixture, billing, facts);

        var confirmedAt = instant.AddMinutes(3);
        fixture.At(confirmedAt);
        using (var processed = await P0212Fixture.PostAsync(billing, requestPath + "/simulator", new { outcome = "Processed" }))
            Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        await Task.WhenAll(P0610Tests.PumpRefundsAsync(fixture), P0610Tests.PumpRefundsAsync(fixture));
        fixture.At(confirmedAt.AddMinutes(5));
        await P0610Tests.PumpRefundsAsync(fixture);

        await AssertAfterConfirmationAsync(fixture, billing, facts, confirmedAt);
        await AssertAuthorizedDestinationsAsync(billing, facts);
        await AssertRevocationAndDowngradeDenialsAsync(fixture, billing, facts);
    }

    private static async Task AssertBeforeConfirmationAsync(
        P0308Fixture fixture,
        P0110CookieBrowser billing,
        FinanceFacts facts)
    {
        var window = P0705Tests.Window(facts.WindowFrom, facts.WindowTo);
        var provider = await P0705Tests.ReadReportAsync(billing, window);
        AssertProviderReceiptsDistinct(provider, facts, confirmedRefunds: 0L, refundCount: 0);

        var scoped = await P0705Tests.ReadReportAsync(billing, $"{window}&accountId={facts.TargetAccount:D}");
        var summary = scoped.GetProperty("summary");
        AssertMoneyTotals(summary, facts.PaidPaise, 1, 0L, 0, facts.PaidPaise);
        var uncertain = Assert.Single(summary.GetProperty("uncertainRefunds").EnumerateArray());
        Assert.Equal("Unknown", uncertain.GetProperty("status").GetString());
        Assert.Equal(1, uncertain.GetProperty("count").GetInt32());
        Assert.Equal(ApprovedRefundPaise.ToString(CultureInfo.InvariantCulture), uncertain.GetProperty("amountPaise").GetString());
        P0705Tests.AssertSettlementUnavailable(summary);

        var refundRow = Assert.Single(P0705Tests.Items(scoped, "Refund"));
        Assert.Equal(facts.TargetAccount, refundRow.GetProperty("accountId").GetGuid());
        Assert.Equal(facts.TargetOrderId, refundRow.GetProperty("orderId").GetGuid());
        Assert.Equal("Unknown", refundRow.GetProperty("status").GetString());

        var attention = await P0706Tests.ReadAttentionAsync(billing, $"{P0706Tests.Route}?accountId={facts.TargetAccount:D}");
        var refundAttention = Assert.Single(P0706Tests.Items(attention, "RefundAttention"));
        Assert.Equal(facts.RefundRequestId, refundAttention.GetProperty("itemId").GetGuid());
        Assert.Equal("Unknown", refundAttention.GetProperty("status").GetString());
        P0706Tests.AssertAction(refundAttention, "ReconcileRefund", facts.TargetAccount, refundRequestId: facts.RefundRequestId);

        var missingInvoice = Assert.Single(P0706Tests.Items(attention, "MissingInvoice"));
        Assert.Equal(facts.TargetOrderId, missingInvoice.GetProperty("orderId").GetGuid());
        P0706Tests.AssertAction(missingInvoice, "UploadAccountingInvoice", facts.TargetAccount, orderId: facts.TargetOrderId);

        Assert.Equal(0L, await QueryConfirmedRefundPaiseAsync(fixture, facts.TargetAccount, facts.WindowFrom, facts.WindowTo));
    }

    private static async Task AssertAfterConfirmationAsync(
        P0308Fixture fixture,
        P0110CookieBrowser billing,
        FinanceFacts facts,
        DateTimeOffset confirmedAt)
    {
        var window = P0705Tests.Window(facts.WindowFrom, facts.WindowTo);
        var provider = await P0705Tests.ReadReportAsync(billing, window);
        AssertProviderReceiptsDistinct(provider, facts, ApprovedRefundPaise, refundCount: 1);

        var scoped = await P0705Tests.ReadReportAsync(billing, $"{window}&accountId={facts.TargetAccount:D}");
        var summary = scoped.GetProperty("summary");
        AssertMoneyTotals(summary, facts.PaidPaise, 1, ApprovedRefundPaise, 1, facts.PaidPaise - ApprovedRefundPaise);
        Assert.Empty(summary.GetProperty("uncertainRefunds").EnumerateArray());
        P0705Tests.AssertSettlementUnavailable(summary);

        var refundRow = Assert.Single(P0705Tests.Items(scoped, "Refund"));
        Assert.Equal(facts.TargetAccount, refundRow.GetProperty("accountId").GetGuid());
        Assert.Equal(facts.TargetOrderId, refundRow.GetProperty("orderId").GetGuid());
        Assert.Equal("Confirmed", refundRow.GetProperty("status").GetString());
        Assert.Equal(confirmedAt, refundRow.GetProperty("eventAt").GetDateTimeOffset());

        var receiptRow = Assert.Single(P0705Tests.Items(scoped, "Receipt"));
        Assert.Equal(facts.TargetOrderId, receiptRow.GetProperty("orderId").GetGuid());
        Assert.Equal(3, receiptRow.GetProperty("shopCount").GetInt32());

        Assert.Equal((facts.PaidPaise, 3L), await QueryReceiptFactsAsync(fixture, facts.TargetAccount, facts.TargetOrderId));
        Assert.Equal((facts.PaidPaise, 3L), await QueryReceiptFactsAsync(fixture, facts.ControlAccount, facts.ControlOrderId));
        var targetConfirmed = await QueryConfirmedRefundPaiseAsync(fixture, facts.TargetAccount, facts.WindowFrom, facts.WindowTo);
        var controlConfirmed = await QueryConfirmedRefundPaiseAsync(fixture, facts.ControlAccount, facts.WindowFrom, facts.WindowTo);
        Assert.Equal(ApprovedRefundPaise, targetConfirmed);
        Assert.Equal(0L, controlConfirmed);

        var attention = await P0706Tests.ReadAttentionAsync(billing, $"{P0706Tests.Route}?accountId={facts.TargetAccount:D}");
        Assert.Empty(P0706Tests.Items(attention, "RefundAttention"));
        var missingInvoice = Assert.Single(P0706Tests.Items(attention, "MissingInvoice"));
        Assert.Equal(facts.TargetOrderId, missingInvoice.GetProperty("orderId").GetGuid());
        P0706Tests.AssertAction(missingInvoice, "UploadAccountingInvoice", facts.TargetAccount, orderId: facts.TargetOrderId);
    }

    private static async Task AssertAuthorizedDestinationsAsync(P0110CookieBrowser billing, FinanceFacts facts)
    {
        using var refundsResponse = await billing.SendAsync(HttpMethod.Get, AdminPath(facts.TargetAccount));
        Assert.Equal("no-store", refundsResponse.Headers.CacheControl?.ToString());
        var refunds = await ReadAsync(refundsResponse, HttpStatusCode.OK);
        var refundItem = Assert.Single(refunds.GetProperty("items").EnumerateArray());
        Assert.Equal(facts.RefundRequestId, refundItem.GetProperty("refundRequestId").GetGuid());
        Assert.Equal("Confirmed", refundItem.GetProperty("status").GetString());
        Assert.Equal(ApprovedRefundPaise, refundItem.GetProperty("approvedAmountPaise").GetInt64());

        var docsPath = $"/api/admin/accounts/{facts.TargetAccount:D}/orders/{facts.TargetOrderId:D}/billing-documents";
        using var docsResponse = await billing.SendAsync(HttpMethod.Get, docsPath);
        Assert.Equal("no-store", docsResponse.Headers.CacheControl?.ToString());
        var docs = await ReadAsync(docsResponse, HttpStatusCode.OK);
        Assert.Equal(facts.TargetOrderId, docs.GetProperty("orderId").GetGuid());
        Assert.Equal(1, docs.GetProperty("paymentConfirmations").GetInt32());
        Assert.Empty(docs.GetProperty("documents").EnumerateArray());
    }

    private static async Task AssertRevocationAndDowngradeDenialsAsync(
        P0308Fixture fixture,
        P0110CookieBrowser revokedBilling,
        FinanceFacts facts)
    {
        var beforeCounts = await ReadFinanceRowCountsAsync(fixture);
        var paths = new[]
        {
            $"{P0705Tests.Window(facts.WindowFrom, facts.WindowTo)}&accountId={facts.TargetAccount:D}",
            $"{P0706Tests.Route}?accountId={facts.TargetAccount:D}",
            AdminPath(facts.TargetAccount),
            $"/api/admin/accounts/{facts.TargetAccount:D}/orders/{facts.TargetOrderId:D}/billing-documents",
        };

        var catalogue = fixture.Checkout.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        await P0206Fixture.GrantAsync(owner, P0114Tests.Invitee, "support");

        // Capability change revokes the prior session (401); fresh sign-in holds valid Support only (403).
        await AssertPathsDeniedWithoutLeakAsync(revokedBilling, paths, HttpStatusCode.Unauthorized, facts);
        using var support = await catalogue.SignInOperatorAsync(fixture.Checkout.Trial.CatalogueManagerSeed!);
        await AssertPathsDeniedWithoutLeakAsync(support, paths, HttpStatusCode.Forbidden, facts);

        Assert.Equal(beforeCounts, await ReadFinanceRowCountsAsync(fixture));
    }

    private static async Task AssertPathsDeniedWithoutLeakAsync(
        P0110CookieBrowser client,
        string[] paths,
        HttpStatusCode expectedStatus,
        FinanceFacts facts)
    {
        foreach (var path in paths)
        {
            using var response = await client.SendAsync(HttpMethod.Get, path);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(
                response.StatusCode == expectedStatus,
                $"{path}: expected {(int)expectedStatus}, got {(int)response.StatusCode}: {body}");
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.DoesNotContain(facts.TargetOrderId.ToString("D"), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(facts.RefundRequestId.ToString("D"), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(facts.PaidPaise.ToString(CultureInfo.InvariantCulture), body, StringComparison.Ordinal);
            Assert.DoesNotContain(ApprovedRefundPaise.ToString(CultureInfo.InvariantCulture), body, StringComparison.Ordinal);
        }
    }

    private static async Task<(long Payments, long FulfilmentShops, long Approvals, long Observations, long Confirmations)>
        ReadFinanceRowCountsAsync(P0308Fixture fixture) =>
    (
        await fixture.CountAsync("verified_payments"),
        await fixture.CountAsync("payment_fulfilment_shops"),
        await fixture.CountAsync("refund_approvals"),
        await fixture.CountAsync("refund_observations"),
        await fixture.CountAsync("payment_confirmations")
    );

    private static void AssertProviderReceiptsDistinct(
        JsonElement report,
        FinanceFacts facts,
        long confirmedRefunds,
        int refundCount)
    {
        var receipts = P0705Tests.Items(report, "Receipt");
        Assert.Equal(2, receipts.Length);
        var targetReceipt = Assert.Single(receipts, row =>
            row.GetProperty("accountId").GetGuid() == facts.TargetAccount
            && row.GetProperty("orderId").GetGuid() == facts.TargetOrderId);
        var controlReceipt = Assert.Single(receipts, row =>
            row.GetProperty("accountId").GetGuid() == facts.ControlAccount
            && row.GetProperty("orderId").GetGuid() == facts.ControlOrderId);
        Assert.NotEqual(
            targetReceipt.GetProperty("factId").GetGuid(),
            controlReceipt.GetProperty("factId").GetGuid());
        Assert.Equal(3, targetReceipt.GetProperty("shopCount").GetInt32());
        Assert.Equal(3, controlReceipt.GetProperty("shopCount").GetInt32());
        var totalGross = facts.PaidPaise * 2;
        AssertMoneyTotals(report.GetProperty("summary"), totalGross, 2, confirmedRefunds, refundCount, totalGross - confirmedRefunds);
    }

    private static void AssertMoneyTotals(
        JsonElement summary,
        long grossPaise,
        int grossCount,
        long refundPaise,
        int refundCount,
        long netPaise)
    {
        Assert.Equal(grossPaise.ToString(CultureInfo.InvariantCulture), P0705Tests.Paise(summary, "verifiedGross"));
        Assert.Equal(grossCount, summary.GetProperty("verifiedGross").GetProperty("count").GetInt32());
        Assert.Equal(refundPaise.ToString(CultureInfo.InvariantCulture), P0705Tests.Paise(summary, "confirmedRefunds"));
        Assert.Equal(refundCount, summary.GetProperty("confirmedRefunds").GetProperty("count").GetInt32());
        Assert.Equal(netPaise.ToString(CultureInfo.InvariantCulture), P0705Tests.Paise(summary, "netConfirmed"));
    }

    private static async Task<(long SumPaise, long DistinctShops)> QueryReceiptFactsAsync(
        P0308Fixture fixture,
        Guid accountId,
        Guid orderId)
    {
        await using var connection = new NpgsqlConnection(fixture.Hosts.LicensingOwner.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT
                (SELECT COALESCE(SUM(v.amount_paise), 0)::bigint
                 FROM public.verified_payments v
                 WHERE v.account_id = $1 AND v.order_id = $2),
                (SELECT COUNT(DISTINCT s.shop_id)::bigint
                 FROM public.payment_fulfilment_shops s
                 WHERE s.account_id = $1 AND s.order_id = $2)
            """, connection);
        command.Parameters.AddWithValue(accountId);
        command.Parameters.AddWithValue(orderId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private static async Task<long> QueryConfirmedRefundPaiseAsync(
        P0308Fixture fixture,
        Guid accountId,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        await using var connection = new NpgsqlConnection(fixture.Hosts.LicensingOwner.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            WITH first_confirmed AS (
                SELECT DISTINCT ON (o.reservation_id)
                    o.reservation_id,
                    o.observed_at
                FROM public.refund_observations o
                WHERE o.outcome = 'Confirmed'
                ORDER BY o.reservation_id, o.observation_id
            )
            SELECT COALESCE(SUM(a.amount_paise), 0)::bigint
            FROM public.refund_approvals a
            JOIN first_confirmed c ON c.reservation_id = a.reservation_id
            WHERE a.account_id = $1
              AND c.observed_at >= $2
              AND c.observed_at < $3
            """, connection);
        command.Parameters.AddWithValue(accountId);
        command.Parameters.AddWithValue(from);
        command.Parameters.AddWithValue(to);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
