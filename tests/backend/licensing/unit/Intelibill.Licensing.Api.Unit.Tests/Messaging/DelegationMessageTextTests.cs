using System.Runtime.CompilerServices;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Merchant-delegated messages carry the verified delegation (its key, path and body digest) and request bodies that
/// hold invitation tokens, names, reasons and digests. Each one, built with a secret in every member that can hold
/// one, prints only its type name, so no log, span or audit row that names the message can carry the secret.
/// </summary>
public sealed class DelegationMessageTextTests
{
    private const string Secret = "delegation-secret-canary";
    private static readonly VerifiedBillingDelegation Proof = new(
        Guid.NewGuid(), Guid.NewGuid(), Secret, Guid.NewGuid(), Guid.NewGuid(), Secret,
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Secret, Secret, Secret);

    private static readonly Dictionary<string, Func<object>> Messages = new(StringComparer.Ordinal)
    {
        [nameof(ReadBillingAccountAccessQuery)] = () => new ReadBillingAccountAccessQuery(Proof),
        [nameof(CreateBillingAccountCommand)] = () =>
            new CreateBillingAccountCommand(Proof, new CreateBillingAccountRequestV1(Guid.NewGuid(), Secret)),
        [nameof(IssueBillingInvitationCommand)] = () =>
            new IssueBillingInvitationCommand(Proof, new IssueBillingInvitationV1(Guid.NewGuid(), 1, Guid.NewGuid(), Secret)),
        [nameof(AcceptBillingInvitationCommand)] = () =>
            new AcceptBillingInvitationCommand(Proof, Guid.NewGuid(), new AcceptBillingInvitationV1(Secret, 1, Secret)),
        [nameof(EditBillingMemberNameCommand)] = () =>
            new EditBillingMemberNameCommand(Proof, new EditBillingMemberNameV1(Secret)),
        [nameof(RemoveBillingManagerCommand)] = () =>
            new RemoveBillingManagerCommand(Proof, Guid.NewGuid(), new RemoveBillingManagerV1(Guid.NewGuid(), 1, Secret)),
        [nameof(IssueBillingOwnershipTransferCommand)] = () => new IssueBillingOwnershipTransferCommand(
            Proof, Guid.NewGuid(), new IssueBillingOwnershipTransferV1(Guid.NewGuid(), 1, Guid.NewGuid(), Secret, Secret, true)),
        [nameof(AcceptBillingOwnershipTransferCommand)] = () => new AcceptBillingOwnershipTransferCommand(
            Proof, Guid.NewGuid(), new AcceptBillingOwnershipTransferV1(Guid.NewGuid(), 1, Secret, true)),
        [nameof(ApplyShopTrialConsentCommand)] = () => new ApplyShopTrialConsentCommand(
            (ShopTrialConsentV1)RuntimeHelpers.GetUninitializedObject(typeof(ShopTrialConsentV1)),
            new TrialDeliveryProof(Guid.NewGuid(), DateTimeOffset.UnixEpoch, Secret)),
    };

    [Theory]
    [InlineData(nameof(ReadBillingAccountAccessQuery))]
    [InlineData(nameof(CreateBillingAccountCommand))]
    [InlineData(nameof(IssueBillingInvitationCommand))]
    [InlineData(nameof(AcceptBillingInvitationCommand))]
    [InlineData(nameof(EditBillingMemberNameCommand))]
    [InlineData(nameof(RemoveBillingManagerCommand))]
    [InlineData(nameof(IssueBillingOwnershipTransferCommand))]
    [InlineData(nameof(AcceptBillingOwnershipTransferCommand))]
    [InlineData(nameof(ApplyShopTrialConsentCommand))]
    public void A_message_holding_a_secret_prints_only_its_type_name(string name)
    {
        var message = Messages[name]();

        var text = message.ToString();

        Assert.Equal(name, message.GetType().Name);
        Assert.Equal(name, text);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_listed_message_has_a_case()
    {
        var cases = typeof(DelegationMessageTextTests).GetMethod(nameof(A_message_holding_a_secret_prints_only_its_type_name))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        Assert.Equal(Messages.Keys.Order(StringComparer.Ordinal), cases.Order(StringComparer.Ordinal));
    }
}
