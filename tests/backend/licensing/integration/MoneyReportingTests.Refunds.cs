using System.Globalization;
using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    /// <summary>
    /// Requested, reserved and unknown refunds stay outside confirmed money; the approved partial amount moves net once,
    /// at the first independently read confirmation, and a later read or a window that ends earlier cannot move it.
    /// </summary>
    [Fact]
    public async Task RefundChangesNetOnlyOnFirstConfirmation()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        using var billing = await SeededBillingAsync(fixture);
        var paid = (long)(await fixture.ScalarAsync("SELECT amount_paise FROM verified_payments"))!;
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));

        var requested = await ReadReportAsync(billing, full);
        AssertRefund(requested, "Requested", 6000, "RequestedAmount");
        AssertNet(requested, paid, 0, paid);

        var path = RequestPath(package.Account, request);
        var endAt = Instant.AddMinutes(2);
        var review = await PreviewAsync(billing, package.Account, request, 4500, "EndAt", endAt);
        await ReadAsync(await ApproveAsync(billing, package.Account, request, Command(review, 4500, "EndAt", endAt)),
            HttpStatusCode.Created);
        var reserved = await ReadReportAsync(billing, full);
        AssertRefund(reserved, "Reserved", 4500, "ApprovedAmount");
        AssertNet(reserved, paid, 0, paid);

        using (var timeout = await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Timeout" }))
        {
            Assert.Equal(HttpStatusCode.OK, timeout.StatusCode);
        }

        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        var unknown = await ReadReportAsync(billing, full);
        AssertRefund(unknown, "Unknown", 4500, "ApprovedAmount");
        AssertContractShape(unknown);
        AssertNet(unknown, paid, 0, paid);
        var uncertain = Assert.Single(unknown.GetProperty("summary").GetProperty("uncertainRefunds").EnumerateArray());
        Assert.Equal(("Unknown", 1, "4500"), (uncertain.GetProperty("status").GetString(), uncertain.GetProperty("count").GetInt32(),
            uncertain.GetProperty("amountPaise").GetString()));

        var confirmedAt = Instant.AddMinutes(3);
        fixture.At(confirmedAt);
        using (var processed = await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Processed" }))
        {
            Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        }

        await Task.WhenAll(RefundReconciliationTests.PumpRefundsAsync(fixture), RefundReconciliationTests.PumpRefundsAsync(fixture));
        fixture.At(confirmedAt.AddMinutes(5));
        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("refund_observations", "outcome = 'Confirmed'"));

        var confirmed = await ReadReportAsync(billing, full);
        var row = AssertRefund(confirmed, "Confirmed", 4500, "ApprovedAmount");
        Assert.Equal(confirmedAt, row.GetProperty("eventAt").GetDateTimeOffset());
        AssertNet(confirmed, paid, 4500, paid - 4500);
        Assert.Empty(confirmed.GetProperty("summary").GetProperty("uncertainRefunds").EnumerateArray());
        AssertSettlementUnavailable(confirmed.GetProperty("summary"));

        // The receipt lies outside this window; its refund does not, so net is negative.
        var refundOnly = await ReadReportAsync(billing, Window(Instant.AddMinutes(1), Instant.AddDays(1)));
        AssertNet(refundOnly, 0, 4500, -4500);
        // A window ending before the confirmation shows the outcome as it was then known.
        var earlier = await ReadReportAsync(billing, Window(Instant.AddDays(-1), confirmedAt));
        AssertRefund(earlier, "Unknown", 4500, "ApprovedAmount");
        AssertNet(earlier, paid, 0, paid);
    }

    private static JsonElement AssertRefund(JsonElement report, string status, long paise, string basis)
    {
        var row = Assert.Single(Items(report, "Refund"));
        Assert.Equal(status, row.GetProperty("status").GetString());
        Assert.Equal(paise.ToString(CultureInfo.InvariantCulture), row.GetProperty("amountPaise").GetString());
        Assert.Equal(basis, row.GetProperty("provenanceBasis").GetString());
        return row;
    }

    private static void AssertNet(JsonElement report, long gross, long refunds, long net)
    {
        var summary = report.GetProperty("summary");
        Assert.Equal(gross.ToString(CultureInfo.InvariantCulture), Paise(summary, "verifiedGross"));
        Assert.Equal(refunds.ToString(CultureInfo.InvariantCulture), Paise(summary, "confirmedRefunds"));
        Assert.Equal(net.ToString(CultureInfo.InvariantCulture), Paise(summary, "netConfirmed"));
    }
}
