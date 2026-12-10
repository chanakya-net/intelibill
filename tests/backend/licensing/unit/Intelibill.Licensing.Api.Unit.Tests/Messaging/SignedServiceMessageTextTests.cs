using System.Runtime.CompilerServices;
using System.Text;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Registrations;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Messages for the merchant's signed calls carry the verified service assertion (its key, digest and the assertion
/// itself), the exact signed body and the decoded event; the registered shop search carries the provider's query and
/// cursor. Each one, built with a secret in every member that can hold one, prints only its type name.
/// </summary>
public sealed class SignedServiceMessageTextTests
{
    private const string Secret = "signed-service-secret-canary";
    private static readonly byte[] SignedBody = Encoding.UTF8.GetBytes(Secret);
    private static readonly VerifiedServiceAssertion Proof = new(
        Guid.NewGuid(), Secret, Secret, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Secret, Secret);

    private static readonly Dictionary<string, Func<object>> Messages = new(StringComparer.Ordinal)
    {
        [nameof(RecordCoverageTransferReceiptCommand)] = () =>
            new RecordCoverageTransferReceiptCommand(Body<TransferReceiptV1>(), SignedBody, Proof),
        [nameof(RecordCoverageTransferConsentCommand)] = () =>
            new RecordCoverageTransferConsentCommand(Body<CoverageTransferShopConsentV1>(), SignedBody, Proof),
        [nameof(RecordCoverageExceptionConsentCommand)] = () =>
            new RecordCoverageExceptionConsentCommand(Body<CoverageReplacementExceptionConsentV1>(), SignedBody, Proof),
        [nameof(RecordCoverageExceptionReceiptCommand)] = () =>
            new RecordCoverageExceptionReceiptCommand(Body<CoverageExceptionReceiptV1>(), SignedBody, Proof),
        [nameof(RecordReplacementConsentCommand)] = () =>
            new RecordReplacementConsentCommand(Body<ReplacementConsentV1>(), SignedBody, Proof),
        [nameof(RecordCoverageSlotConsentCommand)] = () =>
            new RecordCoverageSlotConsentCommand(Body<CoverageSlotConsentV1>(), SignedBody, Proof),
        [nameof(RecordCapacityReceiptCommand)] = () =>
            new RecordCapacityReceiptCommand(Body<CapacityReceiptV1>(), SignedBody, Proof),
        [nameof(RecordReductionReceiptCommand)] = () =>
            new RecordReductionReceiptCommand(Body<ReductionReceiptV1>(), SignedBody, Proof),
        [nameof(AcknowledgeEntitlementSnapshotCommand)] = () =>
            new AcknowledgeEntitlementSnapshotCommand(Body<EntitlementAcknowledgementV1>(), SignedBody, Proof),
        [nameof(ReconcileEntitlementSnapshotCommand)] = () =>
            new ReconcileEntitlementSnapshotCommand(Body<EntitlementReconciliationV1>(), SignedBody, Proof),
        [nameof(RecordDeviceObservationCommand)] = () =>
            new RecordDeviceObservationCommand(Body<OfflineDeviceObservationV1>(), SignedBody, Proof),
        [nameof(ReceiveShopRegistrationCommand)] = () =>
            new ReceiveShopRegistrationCommand(Body<ShopRegistrationV1>(), Secret),
        [nameof(ApplyShopAffiliationDecisionCommand)] = () => new ApplyShopAffiliationDecisionCommand(
            Body<ShopAffiliationDecisionV1>(), new VerifiedAffiliationDelivery(Guid.NewGuid(), DateTimeOffset.UnixEpoch, Secret)),
        [nameof(ReadRegisteredShopsQuery)] = () => new ReadRegisteredShopsQuery(
            new AdminSessionCaller(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch),
            new RegisteredShopRequest(Secret, Secret)),
    };

    [Theory]
    [InlineData(nameof(RecordCoverageTransferReceiptCommand))]
    [InlineData(nameof(RecordCoverageTransferConsentCommand))]
    [InlineData(nameof(RecordCoverageExceptionConsentCommand))]
    [InlineData(nameof(RecordCoverageExceptionReceiptCommand))]
    [InlineData(nameof(RecordReplacementConsentCommand))]
    [InlineData(nameof(RecordCoverageSlotConsentCommand))]
    [InlineData(nameof(RecordCapacityReceiptCommand))]
    [InlineData(nameof(RecordReductionReceiptCommand))]
    [InlineData(nameof(AcknowledgeEntitlementSnapshotCommand))]
    [InlineData(nameof(ReconcileEntitlementSnapshotCommand))]
    [InlineData(nameof(RecordDeviceObservationCommand))]
    [InlineData(nameof(ReceiveShopRegistrationCommand))]
    [InlineData(nameof(ApplyShopAffiliationDecisionCommand))]
    [InlineData(nameof(ReadRegisteredShopsQuery))]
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
        var cases = typeof(SignedServiceMessageTextTests).GetMethod(nameof(A_message_holding_a_secret_prints_only_its_type_name))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        Assert.Equal(Messages.Keys.Order(StringComparer.Ordinal), cases.Order(StringComparer.Ordinal));
    }

    // A decoded event is built without running its constructor: the proof's and body's canary is what each case must not print.
    private static T Body<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}
