using System.Globalization;
using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    /// <summary>
    /// Accepted unpaid orders are judged on evidence before the window end and the frozen cutoff. A browser success
    /// claim is in-flight verification, never revenue; only the still-open known-unpaid subset is forecast, and a quote
    /// leaves the forecast at its exact expiry instant. Unaccepted quotes are not orders.
    /// </summary>
    [Fact]
    public async Task UnpaidAndForecastRespectEvidenceCutoff()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var open = await AcceptedAsync(fixture);
        var claimed = await AcceptedAsync(fixture);
        var attempt = await StartPaymentAsync(claimed.Package, claimed.Quote);
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.VerifyAsync(claimed.Package.Payer.Client, claimed.Quote, attempt, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");
        var late = await AcceptedAsync(fixture);
        var quoted = await fixture.PackageAsync(1, ["Quote Only Branch"]);
        var unaccepted = await FirstQuoteAsync(quoted, "Month");
        var paidAt = Instant.AddMinutes(1);
        fixture.At(paidAt);
        SimulatorPurchaseFixture.AssertStatus(await PayAsync(late.Package, late.Quote), "Verified", "Fulfilled", "Applying");
        Assert.Equal(1L, await fixture.CountAsync("payment_events", "kind = 'VerificationRequested'"));
        Assert.Equal(4L, await fixture.CountAsync("checkout_orders"));
        Assert.Equal(3L, await fixture.CountAsync("checkout_order_acceptances"));
        using var billing = await SeededBillingAsync(fixture);
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));

        var now = await ReadReportAsync(billing, full);
        AssertOrders(now, (open.Quote.OrderId, "Open"), (claimed.Quote.OrderId, "VerificationPending"));
        AssertForecast(now, open.Quote.AmountPaise, 1);
        AssertContractShape(now);
        Assert.Equal(late.Quote.AmountPaise.ToString(CultureInfo.InvariantCulture), Paise(now.GetProperty("summary"), "verifiedGross"));
        Assert.DoesNotContain(now.GetProperty("items").EnumerateArray(), row => row.GetProperty("orderId").GetGuid() == unaccepted.OrderId);

        // The payment lands exactly at the exclusive window end: then it was still an open unpaid order.
        var before = await ReadReportAsync(billing, Window(Instant.AddDays(-1), paidAt));
        AssertOrders(before, (open.Quote.OrderId, "Open"), (claimed.Quote.OrderId, "VerificationPending"), (late.Quote.OrderId, "Open"));
        AssertForecast(before, open.Quote.AmountPaise + late.Quote.AmountPaise, 2);
        Assert.Equal("0", Paise(before.GetProperty("summary"), "verifiedGross"));

        var expiry = open.Quote.ExpiresAt;
        fixture.At(expiry.AddTicks(-10));
        AssertForecast(await ReadReportAsync(billing, full), open.Quote.AmountPaise, 1);
        fixture.At(expiry);
        var expired = await ReadReportAsync(billing, full);
        AssertOrders(expired, (open.Quote.OrderId, "Expired"), (claimed.Quote.OrderId, "VerificationPending"));
        AssertForecast(expired, 0, 0);
        Assert.Equal(expiry, expired.GetProperty("evaluatedAt").GetDateTimeOffset());
    }

    private static async Task<(Package Package, Shared.Contracts.V1.CheckoutQuoteV1 Quote)> AcceptedAsync(
        SubscriptionRenewalFixture fixture)
    {
        var package = await fixture.PackageAsync(1, ["Unpaid Branch"]);
        return (package, await AcceptAsync(package, await FirstQuoteAsync(package, "Month")));
    }

    private static void AssertOrders(JsonElement report, params (Guid Order, string Status)[] expected)
    {
        var rows = Items(report, "Order");
        Assert.Equal(expected.OrderBy(item => item.Order), rows.Select(row => (row.GetProperty("orderId").GetGuid(),
            row.GetProperty("status").GetString()!)).OrderBy(item => item.Item1));
        Assert.All(rows, row => Assert.Equal(row.GetProperty("status").GetString() == "Open",
            row.GetProperty("forecastEligible").GetBoolean()));
        Assert.All(rows, row => Assert.Equal("Purchase", row.GetProperty("orderKind").GetString()));
        Assert.Equal(expected.Length, report.GetProperty("summary").GetProperty("unpaidOrders").GetProperty("count").GetInt32());
    }

    private static void AssertForecast(JsonElement report, long paise, int count)
    {
        var forecast = report.GetProperty("summary").GetProperty("forecast");
        Assert.Equal("IfOpenOrdersPaidInFull", forecast.GetProperty("basis").GetString());
        Assert.Equal(paise.ToString(CultureInfo.InvariantCulture), forecast.GetProperty("amountPaise").GetString());
        Assert.Equal(count, forecast.GetProperty("count").GetInt32());
        AssertSettlementUnavailable(report.GetProperty("summary"));
    }
}
