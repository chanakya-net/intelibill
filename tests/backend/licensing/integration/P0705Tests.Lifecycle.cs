using System.Globalization;
using static Intelibill.Licensing.Integration.Tests.P0308Fixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0705Tests
{
    /// <summary>
    /// Unpaid orders follow their checkout lifecycle as of the boundary: an unstarted or launched order awaiting
    /// payment is open, a definitive failure is terminal, an outstanding claim is unresolved until the provider proves
    /// the order unpaid and resumable, and only open orders enter the forecast.
    /// </summary>
    [Fact]
    public async Task UnpaidOrdersFollowTheCheckoutLifecycle()
    {
        await using var fixture = await P0609Tests.StartAsync(database, Instant);
        var unstarted = await AcceptedAsync(fixture);
        var launched = await AcceptedAsync(fixture);
        await StartPaymentAsync(launched.Package, launched.Quote);
        var failed = await AcceptedAsync(fixture);
        var failedAttempt = await StartPaymentAsync(failed.Package, failed.Quote);
        await P0302Fixture.PostAsync(failed.Package.Payer.Client, P0302Fixture.CapturePath(failed.Quote, failedAttempt),
            new { outcome = "Failed" });
        P0302Fixture.AssertStatus(await P0302Fixture.VerifyAsync(failed.Package.Payer.Client, failed.Quote, failedAttempt),
            "Failed", "NotFulfilled", "NotApplicable");
        var resumed = await AcceptedAsync(fixture);
        var claim = await StartPaymentAsync(resumed.Package, resumed.Quote);
        P0302Fixture.AssertStatus(await P0302Fixture.VerifyAsync(resumed.Package.Payer.Client, resumed.Quote, claim, "Success"),
            "PendingVerification", "NotFulfilled", "NotApplicable");
        using var billing = await SeededBillingAsync(fixture);
        var resumeAt = Instant.AddMinutes(1);
        await RecordResumeAsync(fixture, resumed.Package.Account, claim, resumed.Quote.OrderId, resumeAt);
        fixture.At(resumeAt);
        Assert.Equal(1L, await fixture.CountAsync("payment_events", "kind = 'CheckoutFailed'"));
        Assert.Equal(3L, await fixture.CountAsync("payment_events", "kind = 'SessionRecorded'"));

        var before = await ReadReportAsync(billing, Window(Instant.AddDays(-1), resumeAt));
        AssertOrders(before, (unstarted.Quote.OrderId, "Open"), (launched.Quote.OrderId, "Open"),
            (failed.Quote.OrderId, "Failed"), (resumed.Quote.OrderId, "VerificationPending"));
        AssertForecast(before, unstarted.Quote.AmountPaise + launched.Quote.AmountPaise, 2);
        var now = await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)));
        AssertOrders(now, (unstarted.Quote.OrderId, "Open"), (launched.Quote.OrderId, "Open"),
            (failed.Quote.OrderId, "Failed"), (resumed.Quote.OrderId, "Open"));
        AssertForecast(now, unstarted.Quote.AmountPaise + launched.Quote.AmountPaise + resumed.Quote.AmountPaise, 3);
        AssertContractShape(now);
        Assert.Equal("0", Paise(now.GetProperty("summary"), "verifiedGross"));
    }

    /// <summary>A grace renewal leaves the forecast when its frozen grace window closes, before the quote expires.</summary>
    [Fact]
    public async Task RenewalLeavesForecastAtItsGraceEnd()
    {
        await using var fixture = await P0609Tests.StartAsync(database, Instant);
        var package = await fixture.PackageAsync(1, ["Renewal Branch"]);
        var (first, term) = await PurchaseAsync(package, "Month");
        var graceEnd = first.PreviewEndsAt.AddDays(7);
        fixture.At(graceEnd.AddMinutes(-5));
        var renewal = await AcceptAsync(package, await RenewalQuoteAsync(package, term, "Month"));
        Assert.True(renewal.ExpiresAt > graceEnd);
        using var billing = await SeededBillingAsync(fixture);
        var window = Window(graceEnd.AddDays(-1), graceEnd.AddDays(1));

        fixture.At(graceEnd.AddTicks(-10));
        var open = await ReadReportAsync(billing, window);
        var row = Assert.Single(Items(open, "Order"));
        Assert.Equal(("Open", "Renewal", graceEnd), (row.GetProperty("status").GetString(), row.GetProperty("orderKind").GetString(),
            row.GetProperty("expiresAt").GetDateTimeOffset()));
        AssertForecast(open, renewal.AmountPaise, 1);
        fixture.At(graceEnd);
        var closed = await ReadReportAsync(billing, window);
        Assert.Equal("Expired", Assert.Single(Items(closed, "Order")).GetProperty("status").GetString());
        AssertForecast(closed, 0, 0);
        Assert.Equal(renewal.AmountPaise.ToString(CultureInfo.InvariantCulture),
            Paise(closed.GetProperty("summary"), "unpaidOrders"));
    }

    /// <summary>
    /// The immutable event the reconciler appends once an authenticated provider read proves the claimed order unpaid
    /// and resumable (the local simulator never proves that, so the fixture appends the same fields).
    /// </summary>
    private static Task RecordResumeAsync(P0308Fixture fixture, Guid account, Guid attempt, Guid order, DateTimeOffset at) =>
        LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.payment_events (event_id, account_id, attempt_id, order_id, kind, actor_id, recorded_at)
            VALUES (gen_random_uuid(), '{account:D}', '{attempt:D}', '{order:D}', 'ResumeConfirmed', NULL, '{at:O}'::timestamptz)
            """);
}
