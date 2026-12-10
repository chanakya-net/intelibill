using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Refunds;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Provider payment messages carry the caller's session and request bodies that hold payment references, evidence,
/// reasons, issuer details, file names and document bytes. Each one, built with a secret in every member that can hold
/// one, prints only its type name, so no log, span or audit row that names the message can carry the secret.
/// </summary>
public sealed class ProviderPaymentMessageTextTests
{
    private const string Secret = "provider-payment-secret-canary";
    private static readonly AdminSessionCaller Caller = new(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch);
    private static readonly byte[] Bytes = System.Text.Encoding.UTF8.GetBytes(Secret);

    private static readonly ConfirmManualPayment Payment = new(Guid.NewGuid(), 1, Secret, Secret, Secret, Secret, Secret,
        DateTimeOffset.UnixEpoch, 1, Secret, Secret, true);

    private static readonly UploadBillingDocument Upload = new()
    {
        Kind = Secret, FileName = Secret, MediaType = Secret, Sha256 = Secret, IssuerName = Secret,
        IssuerReference = Secret, PreviewDigest = Secret,
    };

    private static readonly SupersedeBillingDocument Correction = new()
    {
        Kind = Secret, FileName = Secret, MediaType = Secret, Sha256 = Secret, IssuerName = Secret,
        IssuerReference = Secret, Reason = Secret, PreviewDigest = Secret,
    };

    private static readonly Dictionary<string, Func<object>> Messages = new(StringComparer.Ordinal)
    {
        [nameof(SelectPaymentProviderCommand)] = () =>
            new SelectPaymentProviderCommand(Caller, new SelectPaymentProvider(Guid.NewGuid(), 1, Secret, Secret)),
        [nameof(PreviewManualPaymentCommand)] = () =>
            new PreviewManualPaymentCommand(Caller, Guid.NewGuid(), Guid.NewGuid(), Payment),
        [nameof(ConfirmManualPaymentCommand)] = () =>
            new ConfirmManualPaymentCommand(Caller, Guid.NewGuid(), Guid.NewGuid(), Payment),
        [nameof(DecidePaymentReviewCommand)] = () => new DecidePaymentReviewCommand(Caller, Guid.NewGuid(), Guid.NewGuid(),
            new ReviewPaymentCommand(Guid.NewGuid(), 0, Secret, Secret, Secret, Secret)),
        [nameof(RecheckRefundRequestCommand)] = () =>
            new RecheckRefundRequestCommand(Caller, Guid.NewGuid(), Guid.NewGuid(), Secret),
        [nameof(PreviewRefundApprovalCommand)] = () => new PreviewRefundApprovalCommand(Caller, Guid.NewGuid(), Guid.NewGuid(),
            new PreviewRefundApproval(1, Secret)),
        [nameof(ApproveRefundCommand)] = () => new ApproveRefundCommand(Caller, Guid.NewGuid(), Guid.NewGuid(),
            new ApproveRefund(Guid.NewGuid(), 1, Secret, Secret, null, 0, Secret, true)),
        [nameof(PreviewBillingDocumentUploadCommand)] = () =>
            new PreviewBillingDocumentUploadCommand(Caller, Guid.NewGuid(), Guid.NewGuid(), Upload),
        [nameof(UploadBillingDocumentCommand)] = () =>
            new UploadBillingDocumentCommand(Caller, Guid.NewGuid(), Guid.NewGuid(), Upload, Secret, Bytes),
        [nameof(PreviewBillingDocumentSupersessionCommand)] = () => new PreviewBillingDocumentSupersessionCommand(
            Caller, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Correction),
        [nameof(SupersedeBillingDocumentCommand)] = () => new SupersedeBillingDocumentCommand(
            Caller, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Correction, Secret, Bytes),
    };

    [Theory]
    [InlineData(nameof(SelectPaymentProviderCommand))]
    [InlineData(nameof(PreviewManualPaymentCommand))]
    [InlineData(nameof(ConfirmManualPaymentCommand))]
    [InlineData(nameof(DecidePaymentReviewCommand))]
    [InlineData(nameof(RecheckRefundRequestCommand))]
    [InlineData(nameof(PreviewRefundApprovalCommand))]
    [InlineData(nameof(ApproveRefundCommand))]
    [InlineData(nameof(PreviewBillingDocumentUploadCommand))]
    [InlineData(nameof(UploadBillingDocumentCommand))]
    [InlineData(nameof(PreviewBillingDocumentSupersessionCommand))]
    [InlineData(nameof(SupersedeBillingDocumentCommand))]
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
        var cases = typeof(ProviderPaymentMessageTextTests)
            .GetMethod(nameof(A_message_holding_a_secret_prints_only_its_type_name))!
            .GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(data => (string)data.Data[0]!);

        Assert.Equal(Messages.Keys.Order(StringComparer.Ordinal), cases.Order(StringComparer.Ordinal));
    }
}
