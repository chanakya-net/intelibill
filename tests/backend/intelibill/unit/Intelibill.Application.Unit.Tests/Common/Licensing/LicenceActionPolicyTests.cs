using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Application.Unit.Tests.Common.Licensing;

public sealed class LicenceActionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static LicenceActionPolicy CreateSut() => new();

    [Fact]
    public void Missing_projection_is_observe_only_when_switch_is_off()
    {
        var policy = CreateSut();

        var decision = policy.Decide(LicenceAction.NewTrading, null, null, null, Now, enforcementEnabled: false);

        Assert.False(decision.Enforced);
        Assert.Equal(LicenceOutcome.Blocked, decision.Outcome);
        Assert.Equal("AwaitingVerification", decision.Status);
        Assert.Equal(LicenceErrors.VerificationUnavailable, decision.Denial);
    }

    [Theory]
    [InlineData(LicenceAction.NewTrading)]
    [InlineData(LicenceAction.OperationalCapacity)]
    [InlineData(LicenceAction.GeneralStock)]
    public void Missing_projection_blocks_trading_capacity_and_stock_when_switch_is_on(LicenceAction action)
    {
        var policy = CreateSut();

        var decision = policy.Decide(action, null, null, null, Now, enforcementEnabled: true);

        Assert.True(decision.Enforced);
        Assert.Equal(LicenceOutcome.Blocked, decision.Outcome);
        Assert.Equal("AwaitingVerification", decision.Status);
        Assert.Equal(LicenceErrors.VerificationUnavailable, decision.Denial);
    }

    [Theory]
    [InlineData(LicenceAction.Health)]
    [InlineData(LicenceAction.Authentication)]
    [InlineData(LicenceAction.Billing)]
    [InlineData(LicenceAction.History)]
    [InlineData(LicenceAction.MemberRemoval)]
    [InlineData(LicenceAction.InternalService)]
    public void Missing_projection_keeps_control_and_billing_actions_allowed_when_switch_is_on(LicenceAction action)
    {
        var policy = CreateSut();

        var decision = policy.Decide(action, null, null, null, Now, enforcementEnabled: true);

        Assert.True(decision.Enforced);
        Assert.Equal(LicenceOutcome.Allowed, decision.Outcome);
        Assert.Null(decision.Denial);
    }

    [Fact]
    public void Missing_projection_allows_owner_basic_setup_but_blocks_operation_when_switch_is_on()
    {
        var policy = CreateSut();

        var decision = policy.Decide(LicenceAction.BasicShopSetup, null, null, null, Now, enforcementEnabled: true);
        var hint = ShopSetupAccess.Hint(Guid.NewGuid(), ShopRole.Owner, decision);

        Assert.True(decision.Enforced);
        Assert.Equal(LicenceOutcome.RequiresOwnerSetup, decision.Outcome);
        Assert.Null(ShopSetupAccess.Denial(decision, allowSetup: true));
        Assert.Equal(LicenceErrors.VerificationUnavailable, ShopSetupAccess.Denial(decision));
        Assert.True(hint.Enforced);
        Assert.True(hint.CanPrepareTax);
        Assert.False(hint.HasOperatingAccess);
    }

    [Fact]
    public void Unactivated_expired_shop_enforces_only_when_switch_is_on()
    {
        var policy = CreateSut();
        var (shop, account, proofs) = CreateHeads(state: "Expired", activatedAt: null);

        var off = policy.Decide(LicenceAction.NewTrading, shop, account, proofs, Now, enforcementEnabled: false);
        var on = policy.Decide(LicenceAction.NewTrading, shop, account, proofs, Now, enforcementEnabled: true);

        Assert.False(off.Enforced);
        Assert.True(on.Enforced);
        Assert.Equal(LicenceOutcome.Blocked, on.Outcome);
        Assert.Equal(LicenceErrors.Expired, on.Denial);
    }

    [Fact]
    public void Persisted_activation_remains_enforced_after_switch_is_turned_off()
    {
        var policy = CreateSut();
        var (shop, account, proofs) = CreateHeads(state: "Expired", activatedAt: Now.AddDays(-1));

        var decision = policy.Decide(LicenceAction.NewTrading, shop, account, proofs, Now, enforcementEnabled: false);

        Assert.True(decision.Enforced);
        Assert.Equal(LicenceOutcome.Blocked, decision.Outcome);
        Assert.Equal(LicenceErrors.Expired, decision.Denial);
    }

    private static (ShopLicenseState Shop, AccountLicenseRestriction Account, LicenseProofIssuance Proofs) CreateHeads(
        string state,
        DateTimeOffset? activatedAt)
    {
        var accountId = Guid.NewGuid();
        var evidenceId = Guid.NewGuid();
        var shop = new ShopLicenseState
        {
            ShopId = Guid.NewGuid(),
            AccountId = accountId,
            AffiliationRequestId = Guid.NewGuid(),
        };
        shop.Apply(
            1,
            Now.AddMinutes(-5),
            state,
            Guid.NewGuid(),
            "Paid",
            Now.AddDays(-30),
            Now.AddMinutes(-1),
            Now.AddDays(1),
            1,
            3,
            evidenceId);
        if (activatedAt is { } activated)
        {
            var result = shop.ActivateEnforcement(activated);
            Assert.False(result.IsError);
        }

        var account = new AccountLicenseRestriction { AccountId = accountId };
        account.Apply(1, Now.AddMinutes(-5), "Unrestricted", null, evidenceId);
        var proofs = new LicenseProofIssuance(Now.AddMinutes(-4), Now.AddMinutes(-4));
        return (shop, account, proofs);
    }
}
