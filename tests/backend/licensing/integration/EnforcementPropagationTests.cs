using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class EnforcementPropagationTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly DateTimeOffset BaseInstant = new(2027, 2, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly string ValidDigest = new('a', 64);

    [Fact]
    public void ValidAcknowledgementAcceptsNullAndValidEnforcementActivationInstants()
    {
        var now = BaseInstant.AddMinutes(5);
        Assert.True(EntitlementMerchantEvents.IsValidAcknowledgement(CreateAck(), now));
        Assert.True(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(enforcementActivatedAt: BaseInstant), now));
        Assert.True(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(enforcementActivatedAt: BaseInstant.AddSeconds(-30)), now));
        Assert.True(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(disposition: "Superseded", enforcementActivatedAt: BaseInstant), now));
        Assert.True(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(outcome: "NeedsReview", disposition: "ConflictingShopScope", enforcementActivatedAt: null), now));
    }

    [Fact]
    public void ValidAcknowledgementRejectsInvalidEnforcementActivationInstants()
    {
        var now = BaseInstant.AddMinutes(5);
        Assert.False(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(outcome: "NeedsReview", disposition: "ConflictingShopScope", enforcementActivatedAt: BaseInstant), now));
        Assert.False(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(enforcementActivatedAt: BaseInstant.AddTicks(10)), now));
        Assert.False(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(enforcementActivatedAt: BaseInstant.ToOffset(TimeSpan.FromHours(5.5))), now));
        Assert.False(EntitlementMerchantEvents.IsValidAcknowledgement(
            CreateAck(enforcementActivatedAt: BaseInstant.AddTicks(-1)), now));
    }

    [Fact]
    public void StatusAndReportingProjectionsReflectConfirmedEnforcementState()
    {
        var accountId = Guid.NewGuid();
        var enforcedShop = Guid.NewGuid();
        var observeOnlyShop = Guid.NewGuid();
        var activatedAt = BaseInstant.AddMinutes(-2);
        var enforcedSync = CreateSync(activatedAt);
        var observeOnlySync = CreateSync(null);
        var term = CreatePaidTerm(accountId);

        var enforcedShopStatus = SubscriptionStatusProjection.Shop(
            enforcedShop, BaseInstant, new ShopCoverage(accountId, term), commercial: false, enforcedSync);
        Assert.False(enforcedShopStatus.ObserveOnly);
        Assert.Equal(activatedAt, enforcedShopStatus.Synchronization?.EnforcementActivatedAt);

        var observeOnlyShopStatus = SubscriptionStatusProjection.Shop(
            observeOnlyShop, BaseInstant, new ShopCoverage(accountId, term), commercial: false, observeOnlySync);
        Assert.True(observeOnlyShopStatus.ObserveOnly);
        Assert.Null(observeOnlyShopStatus.Synchronization?.EnforcementActivatedAt);

        var withoutSync = SubscriptionStatusProjection.Shop(
            observeOnlyShop, BaseInstant, new ShopCoverage(accountId, term), commercial: false);
        Assert.True(withoutSync.ObserveOnly);

        var rows = new[]
        {
            new AccountTermRow(term, [new CoveredShopV1(enforcedShop, "Enforced"), new CoveredShopV1(observeOnlyShop, "Observe")], 2),
        };
        var mixedAccount = SubscriptionStatusProjection.Account(accountId, BaseInstant, rows, commercial: true,
            new Dictionary<Guid, EntitlementSynchronizationV1>
            {
                [enforcedShop] = enforcedSync,
                [observeOnlyShop] = observeOnlySync,
            });
        Assert.False(mixedAccount.ObserveOnly);
        Assert.Equal(activatedAt, mixedAccount.Items[0].CoveredShops[0].Synchronization?.EnforcementActivatedAt);
        Assert.Null(mixedAccount.Items[0].CoveredShops[1].Synchronization?.EnforcementActivatedAt);

        var observeAccount = SubscriptionStatusProjection.Account(accountId, BaseInstant, rows, commercial: true,
            new Dictionary<Guid, EntitlementSynchronizationV1>
            {
                [enforcedShop] = observeOnlySync,
                [observeOnlyShop] = observeOnlySync,
            });
        Assert.True(observeAccount.ObserveOnly);

        Assert.Null(PropagationV1.From(null));
        Assert.Null(PropagationV1.From(observeOnlySync)?.EnforcementActivatedAt);
        Assert.Equal(activatedAt, PropagationV1.From(enforcedSync)?.EnforcementActivatedAt);
    }

    [Fact]
    public void LegacyTransitionBasisIsRejectedAcrossDomainAndContracts()
    {
        Assert.DoesNotContain("Transition", SubscriptionStatusV1.Bases);
        Assert.False(Enum.TryParse<SubscriptionBasis>("Transition", ignoreCase: true, out _));

        var terms = new PublishedPlanTermsV1(
            Guid.NewGuid(), Guid.NewGuid(), 1, "single-shop", "Starter", 10000, 100000, 1, 5, false, null, null,
            "terms-1", "refund-1", new PublishedTrialPolicyV1(Guid.NewGuid(), 1, 14, 5, 2, "trial-1", false), false);
        Assert.DoesNotContain("Transition", terms.GraceExclusions);

        var snapshot = new ShopEntitlementSnapshotV1(
            1, BaseInstant, "Active", Guid.NewGuid(), "Transition",
            BaseInstant.AddDays(-1), BaseInstant.AddDays(10), BaseInstant.AddDays(10), 1, 5);
        Assert.False(snapshot.IsValid());

        var row = CreatePaidTerm(Guid.NewGuid()) with { Basis = "Transition" };
        Assert.Equal(TermEvidenceState.NeedsReview, SubscriptionStatusProjection.ToFacts(row).Evidence);
    }

    [Fact]
    public async Task ConfirmedEnforcementActivationIsMonotonicAndSurfacedAcrossProviderViews()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database);
        var (owner, account) = await SynchronizationStatusTests.LinkAndConfirmAsync(fixture);
        var manager = fixture.Trial.CatalogueManager!;
        await SynchronizationStatusTests.SaveGrantAsync(fixture, manager, account, owner.ShopId);
        await fixture.DrainAsync(source: true);
        await fixture.DrainAsync(source: false);

        await AssertProviderEnforcementAsync(fixture, manager, account, owner.ShopId, expectedActivatedAt: null);

        var rev3 = await QueueRefreshAsync(fixture, owner.ShopId);
        var rev3Receipt = await EntitlementDeliveryTests.SendReceiptAsync(fixture, rev3);
        var invalidFuture = rev3Receipt with { EnforcementActivatedAt = rev3Receipt.AppliedAt.AddSeconds(1) };
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAcknowledgementAsync(fixture, invalidFuture)).StatusCode);

        var activatedAt = rev3Receipt.AppliedAt;
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAcknowledgementAsync(fixture, rev3Receipt with { EnforcementActivatedAt = activatedAt })).StatusCode);
        await AssertProviderEnforcementAsync(fixture, manager, account, owner.ShopId, expectedActivatedAt: activatedAt);

        var rev4 = await QueueRefreshAsync(fixture, owner.ShopId);
        var rev4Receipt = await EntitlementDeliveryTests.SendReceiptAsync(fixture, rev4);
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAcknowledgementAsync(fixture, rev4Receipt with { EnforcementActivatedAt = null })).StatusCode);
        await AssertProviderEnforcementAsync(fixture, manager, account, owner.ShopId, expectedActivatedAt: activatedAt);
    }

    [Fact]
    public async Task AccountWithoutSubscriptionTermsReportsEnforcedWhenAffiliatedShopIsActivated()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database);
        var (owner, account) = await SynchronizationStatusTests.LinkAndConfirmAsync(fixture);
        var manager = fixture.Trial.CatalogueManager!;
        await fixture.DrainAsync(source: true);
        await fixture.DrainAsync(source: false);

        await AssertProviderEnforcementAsync(fixture, manager, account, owner.ShopId, expectedActivatedAt: null);

        var refresh = await QueueRefreshAsync(fixture, owner.ShopId);
        var receipt = await EntitlementDeliveryTests.SendReceiptAsync(fixture, refresh);
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAcknowledgementAsync(fixture, receipt with { EnforcementActivatedAt = receipt.AppliedAt })).StatusCode);

        await AssertProviderEnforcementAsync(fixture, manager, account, owner.ShopId, expectedActivatedAt: receipt.AppliedAt);
    }

    [Fact]
    public async Task MigrationDropsTransitionFromBasisCheckConstraintsWithNoPendingModelChanges()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database);
        using (var scope = fixture.Hosts.Licensing.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LicensingDbContext>();
            Assert.False(db.Database.HasPendingModelChanges());
        }

        foreach (var constraint in new[] { "subscription_term_facts_basis_check", "operational_closure_reopenings_basis_check" })
        {
            var definition = (string?)(await fixture.SourceScalarAsync(
                $"SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = '{constraint}'"));
            Assert.NotNull(definition);
            Assert.DoesNotContain("Transition", definition, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Paid", definition, StringComparison.Ordinal);
            Assert.Contains("Complimentary", definition, StringComparison.Ordinal);
            Assert.Contains("Temporary", definition, StringComparison.Ordinal);
        }
    }

    private static async Task<EntitlementSnapshotV1> QueueRefreshAsync(EntitlementDeliveryFixture fixture, Guid shopId)
    {
        fixture.Hosts.StatusClock.Now += TimeSpan.FromHours(47);
        await fixture.ScanAsync(source: true);
        return await fixture.LatestSnapshotAsync(shopId);
    }

    private static async Task<HttpResponseMessage> PostAcknowledgementAsync(
        EntitlementDeliveryFixture fixture, EntitlementAcknowledgementV1 ack)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(ack, EntitlementSnapshotsV1.Json);
        using var request = await fixture.Transport.SignedAsync(
            bytes, fixture.AuthClock, merchant: true, path: EntitlementSnapshotsV1.AcknowledgementPath);
        return await fixture.LicensingApi.SendAsync(request);
    }

#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    private static async Task AssertProviderEnforcementAsync(
        EntitlementDeliveryFixture fixture, SessionRefreshCookieBrowser manager, Guid account, Guid shop,
        DateTimeOffset? expectedActivatedAt)
#pragma warning restore IDE0060
    {
        var expectedObserveOnly = expectedActivatedAt is null;
        var shopStatus = await ComplimentaryGrantFixture.ShopStatusAsync(manager, account, shop);
        Assert.Equal(expectedObserveOnly, shopStatus.GetProperty("observeOnly").GetBoolean());
        var sync = shopStatus.GetProperty("synchronization");
        if (expectedActivatedAt is { } expected)
        {
            Assert.Equal(expected, sync.GetProperty("enforcementActivatedAt").GetDateTimeOffset());
        }
        else
        {
            Assert.False(sync.TryGetProperty("enforcementActivatedAt", out _));
        }

        using var accountResponse = await manager.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{account:D}/status");
        Assert.Equal(HttpStatusCode.OK, accountResponse.StatusCode);
        var accountStatus = await accountResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expectedObserveOnly, accountStatus.GetProperty("observeOnly").GetBoolean());

        using var overviewResponse = await manager.SendAsync(HttpMethod.Get, AccessTimelineTests.OverviewPath(account, shop));
        Assert.Equal(HttpStatusCode.OK, overviewResponse.StatusCode);
        var overview = await overviewResponse.Content.ReadFromJsonAsync<JsonElement>();
        var propagation = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("propagation");
        var actual = propagation.GetProperty("enforcementActivatedAt");
        if (expectedActivatedAt is { } expectedOverview)
        {
            Assert.Equal(expectedOverview, actual.GetDateTimeOffset());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, actual.ValueKind);
        }
    }

    private static EntitlementAcknowledgementV1 CreateAck(
        string outcome = "Applied", string disposition = "Applied", DateTimeOffset? enforcementActivatedAt = null) =>
        new(1, Guid.NewGuid(), ValidDigest, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            1, 1, 1, 1, outcome, disposition, BaseInstant, EnforcementActivatedAt: enforcementActivatedAt);

    private static EntitlementSynchronizationV1 CreateSync(DateTimeOffset? enforcementActivatedAt) =>
        new("Applied", "Acknowledged", 1, 1, BaseInstant, 1, 1, BaseInstant, null, enforcementActivatedAt);

    private static TermFactsRow CreatePaidTerm(Guid accountId)
    {
        var anchor = new BillingAnchor(new DateTime(2027, 2, 5, 10, 0, 0), BillingCalendar.Zone, BillingPeriod.Month);
        var startsAt = BillingCalendar.Boundary(anchor, 0);
        var endsAt = BillingCalendar.Boundary(anchor, 1);
        return new(Guid.NewGuid(), accountId, "Grouped", 2, startsAt, endsAt, "Paid", "Month", anchor.LocalStart,
            BillingCalendar.Zone, 0, 5, 149900, "INR", Guid.NewGuid(), "checkout-order", false,
            BillingCalendar.Version, GracePolicy.Version);
    }
}
