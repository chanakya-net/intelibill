using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RefundApprovalTests
{
    [Fact]
    public async Task RefundPreviewDistinguishesCoverageFromRestrictionClosureAndCourtesy()
    {
        await using var fixture = await StartAsync(database, Instant);
        var (package, named, _, request) = await TwoSubscriptionsAsync(fixture);
        var delivery = fixture.Checkout.Delivery;
        var seed = await ManualPaymentTests.EnrollBillingAsync(fixture.Checkout, ManualPaymentTests.BillingEmail);
        using var security = await ReviewedShopReopeningTests.SignInAsync(delivery, "security-administrator");
        using var manager = await fixture.Checkout.Trial.Catalogue.SignInOperatorAsync(
            fixture.Checkout.Trial.CatalogueManagerSeed!, AuditHistoryTests.Invitee);
        using var billing = await fixture.Checkout.Trial.Catalogue.SignInOperatorAsync(seed, ManualPaymentTests.BillingEmail);
        var scheduled = Instant.AddMinutes(1);
        await RestrictionPropagationTests.ApplySuspensionAsync(
            security,
            package.Account,
            "Shop",
            named.Shops[0].ShopId,
            "Trading",
            scheduled);
        await ComplimentaryGrantFixture.GrantAsync(manager, package.Account, ComplimentaryGrantFixture.Draft([named.Shops[1].ShopId],
            Instant, Boundary.AddDays(1)));
        var before = await PreviewAsync(billing, package.Account, request, 4500, "EndAt", Boundary);
        var shops = before.GetProperty("access").GetProperty("shops").EnumerateArray().ToDictionary(s => s.GetProperty("shopId").GetGuid());
        Assert.False(shops[named.Shops[0].ShopId].GetProperty("restricted").GetBoolean());
        Assert.Equal(scheduled, shops[named.Shops[0].ShopId].GetProperty("scheduledRestrictionAt").GetDateTimeOffset());
        Assert.Equal(Boundary.AddDays(1), shops[named.Shops[1].ShopId].GetProperty("courtesyEndsAt").GetDateTimeOffset());
        Assert.Equal("Active", (await TermAsync(named.Shops[0])).GetProperty("state").GetString());
        await ReviewedShopReopeningTests.CloseShopAsync(named.Shops[0], package.Account);
        await AssertCodeAsync(await ApproveAsync(billing, package.Account, request, Command(before, 4500, "EndAt", Boundary)),
            HttpStatusCode.Conflict, "Refund.PreviewStale");
        fixture.At(scheduled);
        var latest = await PreviewAsync(billing, package.Account, request, 4500, "EndAt", Boundary);
        var closed = latest.GetProperty("access").GetProperty("shops").EnumerateArray()
            .Single(s => s.GetProperty("shopId").GetGuid() == named.Shops[0].ShopId);
        Assert.True(closed.GetProperty("closed").GetBoolean());
        Assert.True(closed.GetProperty("restricted").GetBoolean());
        await ReadAsync(await ApproveAsync(billing, package.Account, request, Command(latest, 4500, "EndAt", Boundary)),
            HttpStatusCode.Created);
        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        fixture.At(Boundary);
        Assert.Equal("Closed", (await delivery.LatestSnapshotAsync(named.Shops[0].ShopId)).Shop!.State);
        Assert.Equal("Complimentary", (await TermAsync(named.Shops[1])).GetProperty("basis").GetString());
    }

    [Fact]
    public async Task ImportedPaidTermClipsFebruaryAtTheKolkataMonthEnd()
    {
        var start = AccessStatusFixture.Utc("2027-01-30T22:00:00Z");
        await using var fixture = await StartAsync(database, start);
        var owner = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await AccessStatusFixture.CreateAccountAsync(owner.Client);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial);
        var seed = ImportedPaidTerm(start, plan);
        var term = await AccessStatusFixture.SeedTermAsync(fixture.Hosts, account, seed);
        await AccessStatusFixture.AffiliateAsync(
            fixture.Hosts,
            account,
            owner.UserId,
            owner.ShopId,
            owner.UserId,
            term,
            start,
            seed.EndsAt);

        var paid = await TermAsync(owner);
        Assert.Equal(AccessStatusFixture.Utc("2027-02-27T22:00:00Z"), paid.GetProperty("paidThrough").GetDateTimeOffset());
        Assert.Equal("Complete", paid.GetProperty("evidenceState").GetString());
        Assert.Equal("Paid", paid.GetProperty("basis").GetString());
    }

    private static AccessStatusFixture.TermSeed ImportedPaidTerm(DateTimeOffset start, Guid plan)
    {
        var anchor = new BillingAnchor(BillingCalendar.LocalStart(start), BillingCalendar.Zone, BillingPeriod.Month);
        var (startsAt, endsAt) = BillingCalendar.Period(anchor, 0);
        return new(startsAt, endsAt, Period: anchor.Period.ToString(), Zone: anchor.TimeZone,
            AnchorLocal: anchor.LocalStart.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            PricePaise: 12000, Grouped: true, Capacity: 3, PlanVersionId: plan);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task AdjustedImportedTermRejectsOldCancellationAndPendingShopConsent()
#pragma warning restore CA1506
    {
        var now = BillingAccountsFixture.WholeSecondNow().AddSeconds(1);
        await using var fixture = await StartAsync(database, now, ManualPaymentTests.Settings);
        await BillingAccountsFixture.SetSignInClockAsync(fixture.Hosts.Fixture.Clock, now);
        var owner = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        var extra = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await AccessStatusFixture.CreateAccountAsync(owner.Client);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial);
        var seed = ImportedPaidTerm(now.AddDays(-1), plan);
        var term = await AccessStatusFixture.SeedTermAsync(fixture.Hosts, account, seed);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner, term);
        var package = new Package(owner, account, [owner], plan);
        var cancelPath = ScheduledCancellationTests.CancellationPath(account, term);
        var cancellation = await ScheduledCancellationFixture.PreviewAsync(owner, cancelPath);
        var consent = await ScheduledCancellationFixture.RequestAsync(owner, extra, account, term);
        Assert.Equal("Granted", await ShopAffiliationTests.DecideAsync(extra.Client, consent, "grant"));
        var order = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, package, term, seed.EndsAt);
        await fixture.Checkout.Delivery.ScanAsync(true);
        await RefundRequestTests.DrainAsync(fixture);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        await ReadAsync(
            await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(order), ManualPaymentTests.Receipt(order, now)),
            HttpStatusCode.Created);
        await RefundRequestTests.DrainAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("capacity_increases", "state='Applied'"));
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(owner.Client, account, order.OrderId);
        var request = await RequestRefundAsync(package, order.OrderId, confirmation, order.AmountPaise);
        var boundary = now.AddMinutes(1);
        var preview = await PreviewAsync(billing, account, request, 100, "EndAt", boundary);
        await ReadAsync(await ApproveAsync(billing, account, request, Command(preview, 100, "EndAt", boundary)), HttpStatusCode.Created);
        fixture.At(boundary);
        fixture.Hosts.Fixture.Clock.Now = boundary;
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Client.GetAsync(cancelPath)).StatusCode);
        using var stale = await owner.Client.PostAsJsonAsync(cancelPath, ScheduledCancellationTests.Accept(cancellation, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var list = await owner.Client.GetFromJsonAsync<JsonElement>($"/api/billing/accounts/{account}/affiliations");
        Assert.Empty(list.GetProperty("terms").EnumerateArray());
        Assert.Equal("Accepted", await ShopAffiliationTests.DecideAsync(extra.Client, consent, "accept"));
        await ShopAffiliationTests.WaitForConsentAsync(extra.Client, consent, "NeedsReview");
        Assert.Equal(0L, await fixture.CountAsync("shop_affiliations", $"shop_id='{extra.ShopId}'"));
    }

    [Theory]
    [InlineData("EndAt", 0)]
    [InlineData("TermAdjustment", 7)]
    public async Task AdjustedImportedTermAllowsSpareSlotAssignmentAndRestoredPurchase(string treatment, int graceDays)
    {
        var now = BillingAccountsFixture.WholeSecondNow().AddSeconds(1);
        var deliveries = new AffiliationDeliveryRecorder();
        await using var fixture = await StartAsync(database, now, ManualPaymentTests.Settings,
            services => services.AddSingleton<IStartupFilter>(deliveries));
        await BillingAccountsFixture.SetSignInClockAsync(fixture.Hosts.Fixture.Clock, now);

        var boundary = now.AddDays(5);
        var (package, term) = await SeedAdjustedImportedTermAsync(fixture, now, treatment, boundary);
        var extra = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        await AssignSpareSlotBeforeBoundaryAsync(fixture, package, extra, term, boundary, deliveries);

        foreach (var shop in new[] { package.Payer, extra })
        {
            var active = await TermAsync(shop);
            Assert.Equal("Active", active.GetProperty("state").GetString());
            Assert.Equal(boundary, active.GetProperty("paidThrough").GetDateTimeOffset());
            Assert.Equal(boundary.AddDays(graceDays), active.GetProperty("accessEndsAt").GetDateTimeOffset());
        }

        if (graceDays > 0)
        {
            fixture.At(boundary);
            foreach (var shop in new[] { package.Payer, extra })
            {
                Assert.Equal("Grace", (await TermAsync(shop)).GetProperty("state").GetString());
            }

            using var premature = await TryRenewalQuoteAsync(package, term, "Month");
            Assert.Equal(HttpStatusCode.BadRequest, premature.StatusCode);
        }

        await AssertRestoredPurchaseCoversBothShopsAsync(fixture, package, extra, term, boundary.AddDays(graceDays).AddSeconds(1));
        await RecordAsync("spare-slot-" + treatment, new
        {
            treatment,
            boundary,
            graceDays,
            spareShopAssignedBeforeBoundary = extra.ShopId,
            deliveryStatuses = deliveries.Statuses,
            restoredShopCount = 2,
        });
    }

    private static async Task AssertRestoredPurchaseCoversBothShopsAsync(SubscriptionRenewalFixture fixture, Package package,
        AccessStatusFixture.Merchant extra, Guid term, DateTimeOffset restoredAt)
    {
        fixture.At(restoredAt);
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, term, "Month"));
        Assert.Equal("RestoredAccess", quote.StartRule);
        Assert.Equal(restoredAt, quote.PreviewStartsAt);
        Assert.Equal(2, quote.ShopCount);
        Assert.Equal(4, quote.Capacity);
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);
        for (var delivery = 0; delivery < 2; delivery++)
        {
            SimulatorPurchaseFixture.AssertStatus(await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt),
                "Verified", "Fulfilled", "Applying");
        }

        await RefundRequestTests.DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{term:D}'"));
        Assert.Equal(2L, await fixture.CountAsync("payment_fulfilment_shops", $"order_id = '{quote.OrderId:D}'"));
        foreach (var shop in new[] { package.Payer, extra })
        {
            var restored = await TermAsync(shop);
            Assert.Equal("Active", restored.GetProperty("state").GetString());
            Assert.Equal(restoredAt, restored.GetProperty("startsAt").GetDateTimeOffset());
        }
    }

    private static async Task<(Package Package, Guid Term)> SeedAdjustedImportedTermAsync(
        SubscriptionRenewalFixture fixture, DateTimeOffset now, string treatment, DateTimeOffset boundary)
    {
        var owner = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await AccessStatusFixture.CreateAccountAsync(owner.Client);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial);
        var seed = ImportedPaidTerm(now.AddDays(-1), plan);
        var term = await AccessStatusFixture.SeedTermAsync(fixture.Hosts, account, seed);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner, term);
        var package = new Package(owner, account, [owner], plan);
        var order = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, package, term, seed.EndsAt);
        await fixture.Checkout.Delivery.ScanAsync(true);
        await RefundRequestTests.DrainAsync(fixture);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        await ReadAsync(
            await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(order), ManualPaymentTests.Receipt(order, now)),
            HttpStatusCode.Created);
        await RefundRequestTests.DrainAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(owner.Client, account, order.OrderId);
        var request = await RequestRefundAsync(package, order.OrderId, confirmation, order.AmountPaise);
        var preview = await PreviewAsync(billing, account, request, 100, treatment, boundary);
        await ReadAsync(await ApproveAsync(billing, account, request, Command(preview, 100, treatment, boundary)), HttpStatusCode.Created);
        await RefundRequestTests.DrainAsync(fixture);
        return (package with { Plan = order.PlanVersionId }, term);
    }

    private static async Task AssignSpareSlotBeforeBoundaryAsync(SubscriptionRenewalFixture fixture, Package package,
        AccessStatusFixture.Merchant extra, Guid term, DateTimeOffset boundary, AffiliationDeliveryRecorder deliveries)
    {
        var list = await package.Payer.Client.GetFromJsonAsync<JsonElement>($"/api/billing/accounts/{package.Account:D}/affiliations");
        var offered = Assert.Single(list.GetProperty("terms").EnumerateArray());
        Assert.Equal(term, offered.GetProperty("termId").GetGuid());
        Assert.Equal(boundary, offered.GetProperty("endsAt").GetDateTimeOffset());
        Assert.Equal(4, offered.GetProperty("capacity").GetInt32());

        var key = Guid.NewGuid();
        var body = new { operationKey = key, shopId = extra.ShopId, termId = term, withoutCoverage = false };
        var created = await ReadAsync(await package.Payer.Client.PostAsJsonAsync(
            $"/api/billing/accounts/{package.Account:D}/affiliations", body), HttpStatusCode.Created);
        var replayed = await ReadAsync(await package.Payer.Client.PostAsJsonAsync(
            $"/api/billing/accounts/{package.Account:D}/affiliations", body), HttpStatusCode.Created);
        var requestId = created.GetProperty("requestId").GetGuid();
        Assert.Equal(requestId, replayed.GetProperty("requestId").GetGuid());
        Assert.Equal(boundary, created.GetProperty("term").GetProperty("endsAt").GetDateTimeOffset());

        deliveries.Reset();
        var consent = $"/api/billing/accounts/{package.Account:D}/affiliations/{extra.ShopId:D}/{requestId:D}/consent";
        Assert.Equal("Granted", await ShopAffiliationTests.DecideAsync(extra.Client, consent, "grant"));
        Assert.Equal("Accepted", await ShopAffiliationTests.DecideAsync(extra.Client, consent, "accept"));
        var status = await deliveries.WaitNextAsync();
        Assert.Equal(200, status);
        Assert.DoesNotContain(503, deliveries.Statuses);
        await ShopAffiliationTests.WaitForConsentAsync(extra.Client, consent, "Applied");
        await RefundRequestTests.DrainAsync(fixture);
        var savedEnd = (DateTime)(await fixture.ScalarAsync(
            $"SELECT coverage_ends_at FROM public.shop_affiliations WHERE shop_id = '{extra.ShopId:D}'"))!;
        Assert.Equal(boundary, new DateTimeOffset(DateTime.SpecifyKind(savedEnd, DateTimeKind.Utc)));
    }

    private sealed class AffiliationDeliveryRecorder : IStartupFilter
    {
        private ConcurrentQueue<int> _statuses = new();
        private TaskCompletionSource<int> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int[] Statuses => [.. _statuses];
        internal void Reset() { _statuses = new(); _first = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        internal Task<int> WaitNextAsync() => _first.Task.WaitAsync(TimeSpan.FromSeconds(15));

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, pipeline) =>
            {
                await pipeline(context);
                if (context.Request.Path != ShopAffiliationsV1.DeliveryPath)
                {
                    return;
                }

                _statuses.Enqueue(context.Response.StatusCode);
                _first.TrySetResult(context.Response.StatusCode);
            });
            next(app);
        };
    }
}
