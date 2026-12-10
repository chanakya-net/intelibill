using System.Runtime.CompilerServices;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Application.Subscriptions;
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
        [nameof(AssignCoverageSlotCommand)] = () => new AssignCoverageSlotCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<AssignUnusedCoverageSlotV1>()),
        [nameof(ScheduleCoverageReplacementCommand)] = () => new ScheduleCoverageReplacementCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<ScheduleCoverageReplacementV1>()),
        [nameof(RequestCoverageReplacementExceptionCommand)] = () => new RequestCoverageReplacementExceptionCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<RequestCoverageReplacementExceptionV1>()),
        [nameof(RequestCoverageTransferCommand)] = () => new RequestCoverageTransferCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<RequestCoverageTransferV1>()),
        [nameof(DecideCoverageTransferConsentCommand)] = () => new DecideCoverageTransferConsentCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Secret, Secret, Body<CoverageTransferDecisionV1>()),
        [nameof(CreateCapacityChangeQuoteCommand)] = () => new CreateCapacityChangeQuoteCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<CreateCapacityChangeQuoteV1>()),
        [nameof(ConvertCapacityQuoteCommand)] = () => new ConvertCapacityQuoteCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Body<ConvertCapacityQuoteV1>()),
        [nameof(CreateCapacityReductionOrderCommand)] = () => new CreateCapacityReductionOrderCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Body<CreateReductionOrderV1>()),
        [nameof(ResolveCapacityReductionCommand)] = () => new ResolveCapacityReductionCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Body<ResolveCapacityReductionV1>()),
        [nameof(ScheduleSubscriptionCancellationCommand)] = () => new ScheduleSubscriptionCancellationCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<ScheduleSubscriptionCancellationV1>()),
        [nameof(WithdrawSubscriptionCancellationCommand)] = () => new WithdrawSubscriptionCancellationCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<WithdrawSubscriptionCancellationV1>()),
        [nameof(CloseShopCommand)] = () => new CloseShopCommand(Proof, Guid.NewGuid(), Body<ShopClosureRequestV1>()),
        [nameof(ConfirmAccountClosureCommand)] = () => new ConfirmAccountClosureCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<ConfirmAccountClosureV1>()),
        [nameof(RecordReopeningConsentCommand)] = () => new RecordReopeningConsentCommand(
            Proof, Guid.NewGuid(), Guid.NewGuid(), Body<ReopeningOwnerRequestV1>()),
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
    [InlineData(nameof(AssignCoverageSlotCommand))]
    [InlineData(nameof(ScheduleCoverageReplacementCommand))]
    [InlineData(nameof(RequestCoverageReplacementExceptionCommand))]
    [InlineData(nameof(RequestCoverageTransferCommand))]
    [InlineData(nameof(DecideCoverageTransferConsentCommand))]
    [InlineData(nameof(CreateCapacityChangeQuoteCommand))]
    [InlineData(nameof(ConvertCapacityQuoteCommand))]
    [InlineData(nameof(CreateCapacityReductionOrderCommand))]
    [InlineData(nameof(ResolveCapacityReductionCommand))]
    [InlineData(nameof(ScheduleSubscriptionCancellationCommand))]
    [InlineData(nameof(WithdrawSubscriptionCancellationCommand))]
    [InlineData(nameof(CloseShopCommand))]
    [InlineData(nameof(ConfirmAccountClosureCommand))]
    [InlineData(nameof(RecordReopeningConsentCommand))]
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

    // A request body is built without running its constructor: the proof's canary is what each case must not print.
    private static T Body<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}
