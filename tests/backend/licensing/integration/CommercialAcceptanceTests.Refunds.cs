using System.Net;
using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CommercialAcceptanceTests
{
    private const long Verified = 12000L;
    private const long Held = 4500L;

    /// <summary>
    /// Stories 7–9: an approved refund whose provider outcome is unknown keeps occupying the original receipt while the
    /// active payment profile switches and two operators compete for what remains. Recovery reads only the original
    /// provider, settles that reservation once, and the receipt can never be refunded beyond its verified amount.
    /// </summary>
    [Fact]
    public async Task UnknownRefundKeepsReceiptBoundAcrossSwitchAndContention()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, ProviderSwitchTests.Settings());
        using var owner = await fixture.Checkout.Trial.Catalogue.SignInOwnerAsync();
        await ProviderSwitchTests.SelectProfileAsync(owner, "a", 0);
        var (package, first, confirmation, order) = await RequestedAsync(fixture, 6000L);
        var second = await RequestRefundAsync(package, order, confirmation, 5000L);
        var third = await RequestRefundAsync(package, order, confirmation, 4000L);
        var deadline = (await ShopTermAsync(package, package.Shops[0])).GetProperty("paidThrough").GetDateTimeOffset();
        var (alpha, beta) = await TwoSessionsAsync(fixture);
        using var sessions = new Disposables(alpha, beta);

        var key = Guid.NewGuid();
        var held = await ApproveHeldUnknownAsync(fixture, package, alpha, first, key);
        await ProviderSwitchTests.SelectProfileAsync(owner, "b", 1);
        var winner = await CompeteForRemainderAsync(fixture, package, confirmation, alpha, beta, (second, 5000L), (third, 4000L));

        using var processed = await ComplimentaryGrantFixture.PostAsync(alpha, RequestPath(package.Account, first) + "/simulator",
            new { outcome = "Processed" });
        Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        fixture.At(Instant.AddMinutes(1));
        Assert.Equal(2, await DrainRefundsAsync(fixture));
        await AssertSettledPumpIsIdempotentAsync(fixture, held);

        var recovered = await ReadAsync(await alpha.SendAsync(HttpMethod.Get,
            $"{RequestPath(package.Account, first)}/approvals/operations/{key:D}"), HttpStatusCode.OK);
        Assert.Equal(held, recovered.GetProperty("reservationId").GetGuid());
        Assert.Equal("Confirmed", (await CustomerRefundAsync(package, first)).GetProperty("status").GetString());
        await AssertReceiptBoundAsync(fixture, confirmation, Held + winner.Amount);
        await AssertOriginalProviderOnlyAsync(fixture, held);
        Assert.Equal(deadline, (await ShopTermAsync(package, package.Shops[0])).GetProperty("paidThrough").GetDateTimeOffset());
        var exhausted = Verified - Held - winner.Amount;
        await AssertCodeAsync(await TryPreviewAsync(alpha, package.Account, winner.Loser, exhausted + 1, "Preserve"),
            HttpStatusCode.Conflict, "Refund.AmountExceedsRemaining");
        var exact = await PreviewAsync(alpha, package.Account, winner.Loser, exhausted, "Preserve");
        Assert.Equal(Held + winner.Amount, exact.GetProperty("occupiedAmountPaise").GetInt64());
        Assert.Equal(exhausted, exact.GetProperty("remainingAmountPaise").GetInt64());
    }

    /// <summary>Approves the first request with Preserve, then times its only provider send out under profile A.</summary>
    private static async Task<Guid> ApproveHeldUnknownAsync(SubscriptionRenewalFixture fixture, Package package,
        SessionRefreshCookieBrowser billing, Guid request, Guid key)
    {
        var preview = await PreviewAsync(billing, package.Account, request, Held, "Preserve");
        var receipt = await ReadAsync(await ApproveAsync(billing, package.Account, request,
            Command(preview, Held, "Preserve", key: key)), HttpStatusCode.Created);
        using var timeout = await ComplimentaryGrantFixture.PostAsync(billing, RequestPath(package.Account, request) + "/simulator",
            new { outcome = "Timeout" });
        Assert.Equal(HttpStatusCode.OK, timeout.StatusCode);
        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        Assert.Equal("Unknown", (await CustomerRefundAsync(package, request)).GetProperty("status").GetString());
        Assert.Equal(0L, await fixture.CountAsync("refund_applications"));
        Assert.Equal(1L, await fixture.CountAsync("refund_sends"));
        return receipt.GetProperty("reservationId").GetGuid();
    }

    private sealed record Winner(long Amount, Guid Loser);

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    /// <summary>Two independently authenticated operators race fresh previews behind one held receipt lock.</summary>
    private static async Task<Winner> CompeteForRemainderAsync(SubscriptionRenewalFixture fixture, Package package, Guid confirmation,
        SessionRefreshCookieBrowser alpha, SessionRefreshCookieBrowser beta, (Guid Request, long Paise) a, (Guid Request, long Paise) b)
#pragma warning restore IB1004
    {
        var aPreview = await PreviewAsync(alpha, package.Account, a.Request, a.Paise, "Preserve");
        var bPreview = await PreviewAsync(beta, package.Account, b.Request, b.Paise, "Preserve");
        foreach (var preview in new[] { aPreview, bPreview })
        {
            Assert.Equal(Held, preview.GetProperty("occupiedAmountPaise").GetInt64());
            Assert.Equal(Verified - Held, preview.GetProperty("remainingAmountPaise").GetInt64());
        }
        Task<HttpResponseMessage> one, two;
        await using (var holder = await HoldReceiptAsync(fixture, confirmation))
        {
            one = ApproveAsync(alpha, package.Account, a.Request, Command(aPreview, a.Paise, "Preserve"));
            two = ApproveAsync(beta, package.Account, b.Request, Command(bPreview, b.Paise, "Preserve"));
            Assert.True(await holder.WaitForBlockedAsync() >= 1, "No approval waited behind the receipt lock.");
        }
        using var first = await one;
        using var second = await two;
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict],
            new[] { first.StatusCode, second.StatusCode }.Order().ToArray());
        var (won, lost, loserSession) = first.StatusCode == HttpStatusCode.Created ? (a, b, beta) : (b, a, alpha);
        await AssertCodeAsync(await TryPreviewAsync(loserSession, package.Account, lost.Request, lost.Paise, "Preserve"),
            HttpStatusCode.Conflict, "Refund.AmountExceedsRemaining");
        return new(won.Paise, lost.Request);
    }

    /// <summary>Occupied paise equals each unique reservation counted once and never exceeds the verified receipt.</summary>
    private static async Task AssertReceiptBoundAsync(SubscriptionRenewalFixture fixture, Guid confirmation, long expected)
    {
        var occupied = await fixture.ScalarAsync($"""
            SELECT coalesce(sum(a.amount_paise), 0) FROM (SELECT DISTINCT reservation_id, amount_paise
                FROM public.refund_approvals WHERE confirmation_id = '{confirmation:D}') a
            """);
        Assert.Equal(expected, Convert.ToInt64(occupied, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(expected <= Verified);
        Assert.Equal(2L, await fixture.CountAsync("refund_approvals", $"confirmation_id = '{confirmation:D}'"));
    }

    /// <summary>The held reservation sent once and settled once, all at its original simulator A pin.</summary>
    private static async Task AssertOriginalProviderOnlyAsync(SubscriptionRenewalFixture fixture, Guid reservation)
    {
        var only = $"reservation_id = '{reservation:D}'";
        Assert.Equal(1L, await fixture.CountAsync("refund_sends", only));
        Assert.Equal(1L, await fixture.CountAsync("refund_attempts", $"""
            {only} AND provider_id = '{ProviderSwitchTests.A.ProviderId}' AND provider_account_id =
                '{ProviderSwitchTests.A.ProviderAccountId}'
                AND environment = '{ProviderSwitchTests.A.Environment}'
                AND configuration_version = '{ProviderSwitchTests.A.ConfigurationVersion}'
            """));
        Assert.Equal(1L, await fixture.CountAsync("refund_work", $"{only} AND state = 'Confirmed'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_observations",
            $"{only} AND outcome = 'Confirmed' AND reason = 'OriginalProviderRead'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_bindings", $"""
            {only} AND provider_id = '{ProviderSwitchTests.A.ProviderId}' AND provider_account_id =
                '{ProviderSwitchTests.A.ProviderAccountId}'
            """));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications a", $"""
            disposition = 'Applied' AND EXISTS (SELECT FROM public.refund_attempts t
                WHERE t.decision_id = a.decision_id AND t.{only})
            """));
        Assert.Equal(0L, await fixture.CountAsync("development_gateway_refunds",
            $"provider_account_id = '{ProviderSwitchTests.B.ProviderAccountId}'"));
        Assert.Equal(0L, await fixture.CountAsync("refund_attempts",
            $"provider_account_id = '{ProviderSwitchTests.B.ProviderAccountId}'"));
        Assert.Equal(1L, await fixture.CountAsync("development_gateway_refunds",
            $"provider_account_id = '{ProviderSwitchTests.A.ProviderAccountId}' AND amount_paise = {Held}"));
    }

    /// <summary>Claims due refund work until none remains (held read + winner send), bounded against a runaway loop.</summary>
    private static async Task<int> DrainRefundsAsync(SubscriptionRenewalFixture fixture)
    {
        var claimed = 0;
        while (claimed < 8 && await RunOneRefundAsync(fixture))
        {
            claimed++;
        }

        return claimed;
    }

    /// <summary>A pump after both due items settled claims nothing and adds no send, read, binding or application.</summary>
    private static async Task AssertSettledPumpIsIdempotentAsync(SubscriptionRenewalFixture fixture, Guid held)
    {
        string[] tables = ["refund_sends", "refund_observations", "refund_bindings", "refund_applications",
            "development_gateway_refunds"];
        var before = await CountAllAsync(fixture, tables);
        Assert.False(await RunOneRefundAsync(fixture), "Settled refund work was claimed again.");
        Assert.Equal(before, await CountAllAsync(fixture, tables));
        Assert.Equal(1L, await fixture.CountAsync("refund_observations",
            $"reservation_id = '{held:D}' AND reason = 'OriginalProviderRead'"));
    }

    private static async Task<long[]> CountAllAsync(SubscriptionRenewalFixture fixture, string[] tables)
    {
        var counts = new long[tables.Length];
        for (var i = 0; i < tables.Length; i++)
        {
            counts[i] = await fixture.CountAsync(tables[i]);
        }

        return counts;
    }

    private static async Task<bool> RunOneRefundAsync(SubscriptionRenewalFixture fixture)
    {
        await using var scope = fixture.Hosts.Licensing.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRefundReconciliation>().RunOneAsync(default);
    }

    private static async Task<JsonElement> CustomerRefundAsync(Package package, Guid request) =>
        (await ReadAsync(await package.Payer.Client.GetAsync(RefundRequestTests.RefundsPath(package.Account)), HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray().Single(item => item.GetProperty("refundRequestId").GetGuid() == request);
}
