using System.Globalization;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    /// <summary>
    /// Unpaid orders follow their checkout lifecycle as of the boundary: an unstarted or launched order awaiting
    /// payment is open, a definitive failure is terminal, an outstanding claim is unresolved until the provider proves
    /// the order unpaid and resumable, and only open orders enter the forecast.
    /// </summary>
    [Fact]
    public async Task UnpaidOrdersFollowTheCheckoutLifecycle()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var unstarted = await AcceptedAsync(fixture);
        var launched = await AcceptedAsync(fixture);
        await StartPaymentAsync(launched.Package, launched.Quote);
        var failed = await AcceptedAsync(fixture);
        var failedAttempt = await StartPaymentAsync(failed.Package, failed.Quote);
        await SimulatorPurchaseFixture.PostAsync(
            failed.Package.Payer.Client,
            SimulatorPurchaseFixture.CapturePath(failed.Quote, failedAttempt),
            new { outcome = "Failed" });
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.VerifyAsync(failed.Package.Payer.Client, failed.Quote, failedAttempt),
            "Failed", "NotFulfilled", "NotApplicable");
        var resumed = await AcceptedAsync(fixture);
        var claim = await StartPaymentAsync(resumed.Package, resumed.Quote);
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.VerifyAsync(resumed.Package.Payer.Client, resumed.Quote, claim, "Success"),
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

    /// <summary>
    /// Between committing <c>AttemptStarted</c> and recording <c>SessionRecorded</c>, an interrupted checkout stays
    /// <c>VerificationPending</c>, contributes zero to forecast, and leaves verified gross unchanged; once the
    /// session is recorded, the order enters forecast only at or after the session timestamp.
    /// </summary>
    [Fact]
    public async Task StartedAttemptWithoutSessionExcludesOrderFromForecast()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var interrupted = await AcceptedAsync(fixture);
        var attempt = await RecordStartedAttemptWithoutSessionAsync(
            fixture,
            interrupted.Package,
            interrupted.Quote,
            Instant);
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.StatusAsync(interrupted.Package.Payer.Client, interrupted.Quote),
            "PendingVerification",
            "NotFulfilled",
            "NotApplicable");
        Assert.Equal(1L, await fixture.CountAsync("payment_attempts"));
        Assert.Equal(0L, await fixture.CountAsync("payment_attempt_sessions"));
        Assert.Equal(1L, await fixture.CountAsync("payment_events", "kind = 'AttemptStarted'"));
        Assert.Equal(0L, await fixture.CountAsync("payment_events", "kind = 'SessionRecorded'"));
        Assert.Equal(0L, await fixture.CountAsync("payment_events", "kind = 'VerificationRequested'"));

        using var billing = await SeededBillingAsync(fixture);
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));
        var beforeSession = await ReadReportAsync(billing, full);
        AssertContractShape(beforeSession);
        AssertOrders(beforeSession, (interrupted.Quote.OrderId, "VerificationPending"));
        AssertForecast(beforeSession, 0, 0);
        Assert.Equal("0", Paise(beforeSession.GetProperty("summary"), "verifiedGross"));
        Assert.Equal(
            interrupted.Quote.AmountPaise.ToString(CultureInfo.InvariantCulture),
            Paise(beforeSession.GetProperty("summary"), "unpaidOrders"));

        var sessionAt = Instant.AddMinutes(1);
        await RecordSessionAsync(
            fixture,
            interrupted.Package.Account,
            attempt,
            interrupted.Quote.OrderId,
            sessionAt);
        fixture.At(sessionAt);

        var historical = await ReadReportAsync(billing, Window(Instant.AddDays(-1), sessionAt));
        AssertOrders(historical, (interrupted.Quote.OrderId, "VerificationPending"));
        AssertForecast(historical, 0, 0);
        Assert.Equal("0", Paise(historical.GetProperty("summary"), "verifiedGross"));

        var afterSession = await ReadReportAsync(billing, full);
        AssertOrders(afterSession, (interrupted.Quote.OrderId, "Open"));
        AssertForecast(afterSession, interrupted.Quote.AmountPaise, 1);
        Assert.Equal("0", Paise(afterSession.GetProperty("summary"), "verifiedGross"));
    }

    /// <summary>A grace renewal leaves the forecast when its frozen grace window closes, before the quote expires.</summary>
    [Fact]
    public async Task RenewalLeavesForecastAtItsGraceEnd()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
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
    /// Persists the exact rows <c>StartCheckoutPaymentCommandHandler.BeginAsync</c> commits before dispatching to the
    /// gateway, so the pooled test observes a started attempt with no provider session or verification claim.
    /// </summary>
    private static async Task<Guid> RecordStartedAttemptWithoutSessionAsync(
        SubscriptionRenewalFixture fixture,
        Package package,
        CheckoutQuoteV1 quote,
        DateTimeOffset at)
    {
        var attempt = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var hash = CheckoutPaymentsV1.StartHash(
            quote.OrderId,
            new StartCheckoutPaymentV1(operation, quote.Revision, quote.SnapshotHash));
        await LicensingPostgreSqlFixture.ExecuteAsync(
            fixture.Hosts.LicensingOwner,
            $"""
            INSERT INTO public.payment_attempts (attempt_id, account_id, order_id, operation_key, actor_id,
                request_hash, replay_id, provider_id, provider_account_id, environment, configuration_version,
                amount_paise, currency, snapshot_hash, created_at, selection_revision)
            VALUES ('{attempt:D}', '{package.Account:D}', '{quote.OrderId:D}', '{operation:D}',
                '{package.Payer.UserId:D}', '{hash}', gen_random_uuid(), 'development-simulator',
                'local-simulator', 'Development', 'development-simulator/1', {quote.AmountPaise},
                '{quote.Currency}', '{quote.SnapshotHash}', '{at:O}'::timestamptz,
                (SELECT max(revision) FROM public.payment_provider_selections));
            INSERT INTO public.payment_events (event_id, account_id, attempt_id, order_id, kind, actor_id, recorded_at)
            VALUES (gen_random_uuid(), '{package.Account:D}', '{attempt:D}', '{quote.OrderId:D}',
                'AttemptStarted', '{package.Payer.UserId:D}', '{at:O}'::timestamptz);
            """);
        return attempt;
    }

    private static Task RecordSessionAsync(
        SubscriptionRenewalFixture fixture,
        Guid account,
        Guid attempt,
        Guid order,
        DateTimeOffset at) =>
        LicensingPostgreSqlFixture.ExecuteAsync(
            fixture.Hosts.LicensingOwner,
            $"""
            INSERT INTO public.payment_attempt_sessions (attempt_id, account_id, provider_order_reference,
                launcher_flow, recorded_at)
            VALUES ('{attempt:D}', '{account:D}', 'dev_order_money_reporting_{attempt:N}', '{CheckoutPaymentsV1.SimulatorFlow}',
                '{at:O}'::timestamptz);
            INSERT INTO public.payment_events (event_id, account_id, attempt_id, order_id, kind, actor_id, recorded_at)
            VALUES (gen_random_uuid(), '{account:D}', '{attempt:D}', '{order:D}', 'SessionRecorded', NULL,
                '{at:O}'::timestamptz);
            """);

    /// <summary>
    /// The immutable event the reconciler appends once an authenticated provider read proves the claimed order unpaid
    /// and resumable (the local simulator never proves that, so the fixture appends the same fields).
    /// </summary>
    private static Task RecordResumeAsync(SubscriptionRenewalFixture fixture, Guid account, Guid attempt, Guid order, DateTimeOffset at) =>
        LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.payment_events (event_id, account_id, attempt_id, order_id, kind, actor_id, recorded_at)
            VALUES (gen_random_uuid(), '{account:D}', '{attempt:D}', '{order:D}', 'ResumeConfirmed', NULL, '{at:O}'::timestamptz)
            """);
}
