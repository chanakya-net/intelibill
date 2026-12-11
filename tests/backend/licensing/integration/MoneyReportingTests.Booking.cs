using System.Net;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    /// <summary>
    /// A durable send marker with no conclusive read is an unknown refund, never "approved, not yet sent". The first
    /// valid confirmation in append order books the approved amount; a later backdated read cannot move it across a
    /// window. The cursor fence follows the selected facts: a late commit outside a historical window leaves its walk
    /// usable, while a backdated Unknown → Confirmed change inside it restarts the walk at equal row count.
    /// </summary>
    [Fact]
    public async Task DispatchedRefundStaysUnknownAndBooksOnFirstConfirmation()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        var late = await fixture.PackageAsync(1, ["Late Branch"]);
        using var billing = await SeededBillingAsync(fixture);
        var paid = (long)(await fixture.ScalarAsync("SELECT amount_paise FROM verified_payments"))!;
        var review = await PreviewAsync(billing, package.Account, request, 4500, "Preserve");
        await ReadAsync(await ApproveAsync(billing, package.Account, request, Command(review, 4500, "Preserve")), HttpStatusCode.Created);
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));
        AssertRefund(await ReadReportAsync(billing, full), "Reserved", 4500, "ApprovedAmount");

        var sentAt = Instant.AddMinutes(1);
        await MarkDispatchStartedAsync(fixture, sentAt);
        fixture.At(sentAt);
        var dispatched = await ReadReportAsync(billing, full);
        AssertRefund(dispatched, "Unknown", 4500, "ApprovedAmount");
        AssertNet(dispatched, paid, 0, paid);
        AssertRefund(await ReadReportAsync(billing, Window(Instant.AddDays(-1), sentAt)), "Reserved", 4500, "ApprovedAmount");

        await AssertFenceFollowsSelectedFactsAsync(fixture, billing, late);
        await AssertBookingKeepsAppendOrderAsync(fixture, billing, paid);
    }

    private static async Task AssertFenceFollowsSelectedFactsAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        Package late)
    {
        var historical = Window(Instant.AddDays(-1), Instant.AddMinutes(4));
        fixture.At(Instant.AddMinutes(5));
        var walk = (await ReadReportAsync(billing, historical + "&limit=1")).GetProperty("nextCursor").GetString()!;
        fixture.At(Instant.AddMinutes(4).AddSeconds(30));
        await PurchaseAsync(late, "Month");
        var continued = await ReadReportAsync(billing, historical + "&limit=1&after=" + walk);
        Assert.Single(continued.GetProperty("items").EnumerateArray());

        fixture.At(Instant.AddMinutes(6));
        var first = await ReadReportAsync(billing, historical + "&limit=1");
        var stale = first.GetProperty("nextCursor").GetString()!;
        await RecordConfirmationAsync(fixture, Instant.AddMinutes(3));
        await AssertRefusedAsync(billing, historical + "&limit=1&after=" + stale, HttpStatusCode.Conflict, "Reporting.Restart");
        var restarted = await ReadReportAsync(billing, historical);
        Assert.Equal(2, restarted.GetProperty("items").GetArrayLength());
        AssertRefund(restarted, "Confirmed", 4500, "ApprovedAmount");
    }

    /// <summary>A second confirmation appended later but dated earlier neither moves nor duplicates the booking.</summary>
    private static async Task AssertBookingKeepsAppendOrderAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        long paid)
    {
        await RecordConfirmationAsync(fixture, Instant.AddSeconds(30));
        Assert.Equal(2L, await fixture.CountAsync("refund_observations", "outcome = 'Confirmed'"));
        var booked = await ReadReportAsync(billing, Window(Instant.AddMinutes(2), Instant.AddDays(1)));
        var row = AssertRefund(booked, "Confirmed", 4500, "ApprovedAmount");
        Assert.Equal(Instant.AddMinutes(3), row.GetProperty("eventAt").GetDateTimeOffset());
        Assert.Equal(1, booked.GetProperty("summary").GetProperty("confirmedRefunds").GetProperty("count").GetInt32());
        var before = await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddMinutes(2)));
        AssertRefund(before, "Unknown", 4500, "ApprovedAmount");
        AssertNet(before, paid, 0, paid);
        var gross = (long)(decimal)(await fixture.ScalarAsync("SELECT sum(amount_paise) FROM verified_payments"))!;
        Assert.True(gross > paid);
        AssertNet(await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1))), gross, 4500, gross - 4500);
    }

    /// <summary>
    /// What <c>start_refund_send</c> commits immediately before the provider POST, as if the process then stopped:
    /// the durable send marker and an unknown work state, with no observation yet.
    /// </summary>
    private static Task MarkDispatchStartedAsync(SubscriptionRenewalFixture fixture, DateTimeOffset at) =>
        LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.refund_sends (reservation_id, started_at) SELECT reservation_id, '{at:O}'::timestamptz
            FROM public.refund_attempts;
            UPDATE public.refund_work SET state = 'Unknown', reason = 'DispatchStarted', checks = 0, due_at = 'infinity'
            WHERE reservation_id IN (SELECT reservation_id FROM public.refund_attempts);
            """);

    /// <summary>The observation <c>finish_refund</c> appends for an independently read provider confirmation.</summary>
    private static Task RecordConfirmationAsync(SubscriptionRenewalFixture fixture, DateTimeOffset observedAt) =>
        LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.refund_observations (reservation_id, observed_at, outcome, reason, refund_reference)
            SELECT reservation_id, '{observedAt:O}'::timestamptz, 'Confirmed', 'OriginalProviderRead', 'rfnd_money_reporting_fixture'
            FROM public.refund_attempts
            """);
}
