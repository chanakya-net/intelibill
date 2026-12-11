using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>Previews attaching a billing document to an accepted order under live payment authority, without writing.</summary>
public sealed class PreviewBillingDocumentUploadCommandHandler(IManualPaymentStore authority, ICheckoutOrderStore orders,
    IBillingDocumentStore documents, BillingDocumentMetadataValidator metadataValidator, CheckoutClock clock)
{
    public Task<ErrorOr<BillingDocumentPreview>> Handle(PreviewBillingDocumentUploadCommand message, CancellationToken ct)
    {
        var (caller, account, order, metadata) = message;
        return authority.InManualScopeAsync<BillingDocumentPreview>(caller, (account, order), false, false, async (_, token) =>
        {
            if (metadata is null)
            {
                return Errors.BillingDocument.Invalid;
            }

            if (BillingDocumentRules.MetadataRefusal(metadata, clock.Time.GetUtcNow()) is { } refusal)
            {
                return refusal;
            }

            if (!metadataValidator.Validate(metadata).IsValid)
            {
                return Errors.BillingDocument.Invalid;
            }

            var accepted = await BillingDocumentRules.AcceptedOrderAsync(orders, account, order, token);
            if (accepted is null)
            {
                return Errors.BillingDocument.OrderNotFound;
            }

            return new BillingDocumentPreview(account, order, accepted,
                await documents.CountConfirmationsAsync(account, order, token),
                metadata, BillingDocumentRules.UploadPreviewDigest(account, order, accepted, metadata));
        }, ct);
    }
}
