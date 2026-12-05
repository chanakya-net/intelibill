using Intelibill.Infrastructure.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Billing;

public sealed class SubscriptionStatusContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Shop_status_accepts_coherent_observe_only_and_enforced_answers()
    {
        var shopId = Guid.NewGuid();
        var observeOnly = ShopStatus(shopId, observeOnly: true, sync: AppliedSync(enforcementActivatedAt: null));
        var enforced = ShopStatus(shopId, observeOnly: false, sync: AppliedSync(enforcementActivatedAt: Now.AddMinutes(-2)));

        Assert.True(SubscriptionStatusContract.IsValidShop(observeOnly, shopId));
        Assert.True(SubscriptionStatusContract.IsValidShop(enforced, shopId));
    }

    [Fact]
    public void Shop_status_rejects_incoherent_observe_only_or_activation_timestamp()
    {
        var shopId = Guid.NewGuid();
        var claimedObserveOnly = ShopStatus(shopId, observeOnly: true, sync: AppliedSync(enforcementActivatedAt: Now.AddMinutes(-2)));
        var claimedEnforcedWithoutActivation = ShopStatus(shopId, observeOnly: false, sync: AppliedSync(enforcementActivatedAt: null));
        var claimedEnforcedWithoutSync = ShopStatus(shopId, observeOnly: false, sync: null);
        var activationAfterSync = ShopStatus(shopId, observeOnly: false, sync: AppliedSync(enforcementActivatedAt: Now.AddMinutes(1)));
        var activationWithoutConfirmation = ShopStatus(
            shopId,
            observeOnly: false,
            sync: new EntitlementSynchronizationV1(
                "Pending",
                "Queued",
                1,
                1,
                Now.AddMinutes(-5),
                null,
                null,
                null,
                null,
                Now.AddMinutes(-5)));
        var nonUtcActivation = ShopStatus(
            shopId,
            observeOnly: false,
            sync: AppliedSync(enforcementActivatedAt: Now.AddMinutes(-2).ToOffset(TimeSpan.FromHours(5))));

        Assert.False(SubscriptionStatusContract.IsValidShop(claimedObserveOnly, shopId));
        Assert.False(SubscriptionStatusContract.IsValidShop(claimedEnforcedWithoutActivation, shopId));
        Assert.False(SubscriptionStatusContract.IsValidShop(claimedEnforcedWithoutSync, shopId));
        Assert.False(SubscriptionStatusContract.IsValidShop(activationAfterSync, shopId));
        Assert.False(SubscriptionStatusContract.IsValidShop(activationWithoutConfirmation, shopId));
        Assert.False(SubscriptionStatusContract.IsValidShop(nonUtcActivation, shopId));
    }

    [Fact]
    public void Shop_and_account_status_reject_removed_transition_basis()
    {
        var shopId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var transitionTerm = Term(basis: "Transition");
        var shopStatus = ShopStatus(shopId, observeOnly: true, sync: null, term: transitionTerm);
        var accountStatus = AccountStatus(
            accountId,
            observeOnly: true,
            items: [new AccountTermStatusV1(transitionTerm, [new CoveredShopV1(shopId, "Shop", null)], 1)]);

        Assert.False(SubscriptionStatusContract.IsValidShop(shopStatus, shopId));
        Assert.False(SubscriptionStatusContract.IsValidAccount(accountStatus, accountId, after: null));
    }

    [Fact]
    public void Account_status_validates_enforced_and_observe_only_coherence_across_covered_shops()
    {
        var accountId = Guid.NewGuid();
        var firstShop = Guid.NewGuid();
        var secondShop = Guid.NewGuid();
        var observeOnlyShop = new CoveredShopV1(firstShop, "First", AppliedSync(enforcementActivatedAt: null));
        var enforcedShop = new CoveredShopV1(secondShop, "Second", AppliedSync(enforcementActivatedAt: Now.AddMinutes(-3)));

        var allObserveOnly = AccountStatus(
            accountId,
            observeOnly: true,
            items: [new AccountTermStatusV1(Term(), [observeOnlyShop], 1)]);
        var mixedEnforced = AccountStatus(
            accountId,
            observeOnly: false,
            items: [new AccountTermStatusV1(Term(), [observeOnlyShop, enforcedShop], 2)]);
        var mixedClaimingObserveOnly = mixedEnforced with { ObserveOnly = true };
        var enforcedWithoutCoveredTerm = AccountStatus(accountId, observeOnly: false, items: []);
        var enforcedViaUnlistedShop = allObserveOnly with { ObserveOnly = false };

        Assert.True(SubscriptionStatusContract.IsValidAccount(allObserveOnly, accountId, after: null));
        Assert.True(SubscriptionStatusContract.IsValidAccount(mixedEnforced, accountId, after: null));
        Assert.False(SubscriptionStatusContract.IsValidAccount(mixedClaimingObserveOnly, accountId, after: null));
        Assert.True(SubscriptionStatusContract.IsValidAccount(enforcedWithoutCoveredTerm, accountId, after: null));
        Assert.True(SubscriptionStatusContract.IsValidAccount(enforcedViaUnlistedShop, accountId, after: null));
    }

    private static EntitlementSynchronizationV1 AppliedSync(DateTimeOffset? enforcementActivatedAt) => new(
        "Applied",
        "Acknowledged",
        1,
        1,
        Now.AddMinutes(-5),
        1,
        1,
        Now.AddMinutes(-1),
        null,
        enforcementActivatedAt);

    private static SubscriptionTermStatusV1 Term(string basis = "Paid") => new(
        Guid.NewGuid(),
        "Active",
        "Complete",
        basis,
        "Monthly",
        "Asia/Kolkata",
        Now.AddDays(-10),
        Now.AddDays(20),
        null,
        Now.AddDays(20),
        Now.AddDays(20),
        null,
        "Independent",
        1,
        3,
        "plan/1",
        false,
        null,
        null);

    private static ShopSubscriptionStatusV1 ShopStatus(
        Guid shopId,
        bool observeOnly,
        EntitlementSynchronizationV1? sync,
        SubscriptionTermStatusV1? term = null)
    {
        var effectiveTerm = term ?? Term();
        return new ShopSubscriptionStatusV1(
            SubscriptionStatusV1.SchemaVersion,
            shopId,
            Now,
            effectiveTerm.State,
            effectiveTerm,
            Guid.NewGuid(),
            observeOnly,
            sync?.State ?? SubscriptionStatusV1.NotAvailable,
            SubscriptionStatusV1.NotAvailable,
            sync);
    }

    private static AccountSubscriptionStatusV1 AccountStatus(
        Guid accountId,
        bool observeOnly,
        AccountTermStatusV1[] items) => new(
            SubscriptionStatusV1.SchemaVersion,
            accountId,
            Now,
            items,
            null,
            observeOnly,
            SubscriptionStatusV1.Summarize(items.SelectMany(item => item.CoveredShops)),
            SubscriptionStatusV1.NotAvailable);
}
