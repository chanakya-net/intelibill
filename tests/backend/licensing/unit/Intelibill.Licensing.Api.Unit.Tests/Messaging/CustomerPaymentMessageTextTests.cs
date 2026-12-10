using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Refunds;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Customer payment messages carry the verified delegation (its key, path and body digest), request bodies that hold
/// snapshot hashes, terms versions, the launcher's payment proof and refund reasons, a provider's signed webhook and
/// a billing contact's emailed proof.
/// Each one, built with a secret in every member that can hold one, prints only its type name, so no log, span or
/// audit row that names the message can carry it.
/// </summary>
public sealed class CustomerPaymentMessageTextTests
{
    private const string Secret = "customer-payment-secret-canary";
    private static readonly VerifiedBillingDelegation Proof = new(
        Guid.NewGuid(), Guid.NewGuid(), Secret, Guid.NewGuid(), Guid.NewGuid(), Secret,
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Secret, Secret, Secret);

    private static readonly Dictionary<string, Func<object>> Messages = new(StringComparer.Ordinal)
    {
        [nameof(CreateCheckoutOrderCommand)] = () => new CreateCheckoutOrderCommand(Proof, Guid.NewGuid(),
            new CreateCheckoutQuoteV1(Guid.NewGuid(), Guid.NewGuid(), Secret, [], 0, 1)),
        [nameof(AcceptCheckoutOrderCommand)] = () => new AcceptCheckoutOrderCommand(Proof, Guid.NewGuid(), Guid.NewGuid(),
            new AcceptCheckoutQuoteV1(Guid.NewGuid(), 1, Secret, Secret, Secret, true)),
        [nameof(ReadCheckoutOrderQuery)] = () => new ReadCheckoutOrderQuery(Proof, Guid.NewGuid(), Guid.NewGuid(), Secret),
        [nameof(ReadCheckoutShopsQuery)] = () => new ReadCheckoutShopsQuery(Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
        [nameof(ReadCheckoutPaymentQuery)] = () => new ReadCheckoutPaymentQuery(Proof, Guid.NewGuid(), Guid.NewGuid()),
        [nameof(ListCheckoutPaymentConfirmationsQuery)] = () =>
            new ListCheckoutPaymentConfirmationsQuery(Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
        [nameof(ReadCheckoutPaymentConfirmationDocumentQuery)] = () =>
            new ReadCheckoutPaymentConfirmationDocumentQuery(Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
        [nameof(StartCheckoutPaymentCommand)] = () => new StartCheckoutPaymentCommand(Proof, Guid.NewGuid(), Guid.NewGuid(),
            new StartCheckoutPaymentV1(Guid.NewGuid(), 1, Secret)),
        [nameof(VerifyCheckoutPaymentCommand)] = () => new VerifyCheckoutPaymentCommand(Proof, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), new VerifyCheckoutPaymentV1(Secret, new Dictionary<string, string> { [Secret] = Secret })),
        [nameof(SimulateCheckoutCaptureCommand)] = () => new SimulateCheckoutCaptureCommand(Proof, Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), new SimulateCheckoutCaptureV1(Secret)),
        [nameof(CreateRefundRequestCommand)] = () => new CreateRefundRequestCommand(Proof, Guid.NewGuid(),
            new CreateRefundRequestV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, Secret)),
        [nameof(ListRefundRequestsQuery)] = () => new ListRefundRequestsQuery(Proof, Guid.NewGuid(), Guid.NewGuid()),
        [nameof(ReceiveGatewayWebhookCommand)] = () => new ReceiveGatewayWebhookCommand(Secret,
            System.Text.Encoding.UTF8.GetBytes(Secret), new Dictionary<string, string> { [Secret] = Secret }),
        [nameof(ConfirmBillingContactProofCommand)] = () => new ConfirmBillingContactProofCommand(Guid.NewGuid(), Guid.NewGuid(),
            new ConfirmBillingContactConsentRequestV1(Guid.NewGuid(), Secret, Secret, true, Secret)),
        [nameof(ListCustomerBillingDocumentsQuery)] = () =>
            new ListCustomerBillingDocumentsQuery(Proof, Guid.NewGuid(), Guid.NewGuid(), 2),
        [nameof(ReadCustomerBillingDocumentContentQuery)] = () =>
            new ReadCustomerBillingDocumentContentQuery(Proof, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
    };

    [Theory]
    [InlineData(nameof(CreateCheckoutOrderCommand))]
    [InlineData(nameof(AcceptCheckoutOrderCommand))]
    [InlineData(nameof(ReadCheckoutOrderQuery))]
    [InlineData(nameof(ReadCheckoutShopsQuery))]
    [InlineData(nameof(ReadCheckoutPaymentQuery))]
    [InlineData(nameof(ListCheckoutPaymentConfirmationsQuery))]
    [InlineData(nameof(ReadCheckoutPaymentConfirmationDocumentQuery))]
    [InlineData(nameof(StartCheckoutPaymentCommand))]
    [InlineData(nameof(VerifyCheckoutPaymentCommand))]
    [InlineData(nameof(SimulateCheckoutCaptureCommand))]
    [InlineData(nameof(CreateRefundRequestCommand))]
    [InlineData(nameof(ListRefundRequestsQuery))]
    [InlineData(nameof(ReceiveGatewayWebhookCommand))]
    [InlineData(nameof(ConfirmBillingContactProofCommand))]
    [InlineData(nameof(ListCustomerBillingDocumentsQuery))]
    [InlineData(nameof(ReadCustomerBillingDocumentContentQuery))]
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
        var cases = typeof(CustomerPaymentMessageTextTests)
            .GetMethod(nameof(A_message_holding_a_secret_prints_only_its_type_name))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        Assert.Equal(Messages.Keys.Order(StringComparer.Ordinal), cases.Order(StringComparer.Ordinal));
    }
}
