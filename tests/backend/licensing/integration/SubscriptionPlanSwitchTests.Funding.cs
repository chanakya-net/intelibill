using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionPlanSwitchTests
{
    [Fact]
    public async Task RoundedIncreaseReceiptsAndCarriedCreditFundSuccessiveSwitches()
    {
        await using var fixture = await StartAsync(database, April1);
        var package = await fixture.PackageAsync(1);
        var initial = await CapacityReductionTests.PublishReductionPlanAsync(
            fixture, "multi-shop", "Capacity", 2, 5, 100, extraShopsOffered: true, extraShopMonthlyPricePaise: 721);
        package = package with { Plan = initial };
        var (purchase, term) = await PurchaseAsync(package, "Month");
        await DrainAsync(fixture);
        fixture.At(April1.AddMinutes(30));
        var first = await ApplyExtraShopAsync(fixture, package, term, 2, purchase.PreviewEndsAt);
        fixture.At(April1.AddSeconds(1950));
        var second = await ApplyExtraShopAsync(fixture, package, term, 3, purchase.PreviewEndsAt);
        var funding = new[] { purchase, first, second };
        Assert.Equal(new long[] { 100, 720, 720 }, funding.Select(q => q.AmountPaise));

        var switchAt = April1.AddSeconds(2000);
        fixture.At(switchAt);
        var target = await CapacityReductionTests.PublishReductionPlanAsync(fixture, "multi-shop", "Four shops", 4, 5, 2000);
        package = package with { Plan = target };
        var quote = await RenewalQuoteAsync(package, term, "Month");
        Assert.Equal(1542, quote.PlanSwitch!.PriorPricePaise);
        Assert.Equal(funding.Sum(q => q.AmountPaise), quote.PlanSwitch.CreditPaise);
        Assert.Equal(460, quote.AmountPaise);
        var paid = await PayAsync(package, await AcceptAsync(package, quote));
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Fulfilled", "Applying");
        await DrainAsync(fixture);
        foreach (var source in funding)
        {
            await AssertReceiptBalanceAsync(fixture, package, source, quote.OrderId, source.AmountPaise);
        }

        fixture.At(switchAt.AddDays(3));
        var successor = paid.GetProperty("termId").GetGuid();
        var next = await RenewalQuoteAsync(package, successor, "Year");
        Assert.Equal(1800, next.PlanSwitch!.CreditPaise);
        var final = await PayAsync(package, await AcceptAsync(package, next));
        SimulatorPurchaseFixture.AssertStatus(final, "Verified", "Fulfilled", "Applying");
        await AssertReceiptBalanceAsync(fixture, package, quote, next.OrderId, 260);
        foreach (var source in funding)
        {
            await AssertReceiptBalanceAsync(fixture, package, source, quote.OrderId, source.AmountPaise);
        }
    }

    private static async Task<CheckoutQuoteV1> ApplyExtraShopAsync(
        SubscriptionRenewalFixture fixture, Package package, Guid term, int capacity, DateTimeOffset end)
    {
        using var response = await PostQuoteAsync(package, term, Request(package.Plan, capacity + 1, capacity, end));
        response.EnsureSuccessStatusCode();
        var preview = await response.Content.ReadFromJsonAsync<JsonElement>();
        var path = $"{QuotesPath(package.Account, term)}/{preview.GetProperty("quoteId").GetGuid():D}/order";
        using var converted = await package.Payer.Client.PostAsJsonAsync(path, new
        {
            operationKey = Guid.NewGuid(),
            snapshotHash = preview.GetProperty("snapshotHash").GetString(),
        });
        Assert.True(converted.IsSuccessStatusCode, await converted.Content.ReadAsStringAsync());
        var order = await AcceptAsync(package, (await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        await fixture.Checkout.Delivery.ScanAsync(true);
        await DrainAsync(fixture);
        await PayAsync(package, order);
        await DrainAsync(fixture);
        await DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("capacity_increases", $"order_id='{order.OrderId:D}' AND state='Applied'"));
        return order;
    }

    private static async Task AssertReceiptBalanceAsync(
        SubscriptionRenewalFixture fixture, Package package, CheckoutQuoteV1 source, Guid switchOrder, long allocated)
    {
        var path = $"/api/billing/accounts/{package.Account:D}/orders/{source.OrderId:D}/payment/confirmations";
        var receipt = Assert.Single((await package.Payer.Client.GetFromJsonAsync<PaymentConfirmationV1[]>(path))!);
        Assert.Equal(source.AmountPaise, receipt.AmountPaise);
        Assert.Equal(source.AmountPaise - allocated, receipt.RefundableAmountPaise);
        Assert.Equal(allocated, await fixture.ScalarAsync($"""
            SELECT amount_paise FROM plan_switch_credit_allocations
            WHERE order_id='{switchOrder:D}' AND confirmation_id='{receipt.ConfirmationId:D}'
            """));
    }
}
