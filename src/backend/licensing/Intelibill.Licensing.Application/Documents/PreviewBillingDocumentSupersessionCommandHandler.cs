using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// Previews correcting an order's latest billing document under live payment authority, without writing.
/// </summary>
public sealed class PreviewBillingDocumentSupersessionCommandHandler(IManualPaymentStore authority, ICheckoutOrderStore orders,
    IBillingDocumentStore documents, SupersedeBillingDocumentMetadataValidator metadataValidator, CheckoutClock clock)
{
    public Task<ErrorOr<BillingDocumentSupersessionPreview>> Handle(PreviewBillingDocumentSupersessionCommand message,
        CancellationToken ct)
    {
        var (caller, account, order, predecessorId, metadata) = message;
        return authority.InManualScopeAsync<BillingDocumentSupersessionPreview>(caller, (account, order), false, false,
            async (_, token) =>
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

                var predecessor = await documents.FindVersionAsync(account, order, predecessorId, token);
                if (predecessor is null)
                {
                    return Errors.BillingDocument.PredecessorNotFound;
                }

                var latest = await documents.FindLatestAsync(account, order, token);
                if (latest is null || latest.VersionId != predecessor.VersionId)
                {
                    return Errors.BillingDocument.PredecessorStale;
                }

                var confirmations = await documents.CountConfirmationsAsync(account, order, token);
                var digest = BillingDocumentRules.SupersedePreviewDigest(account, order, accepted, predecessor, metadata);
                return new BillingDocumentSupersessionPreview(account, order, accepted, confirmations,
                    predecessor.DocumentId, predecessor.VersionId, predecessor.Version, predecessor.Version + 1,
                    CopyMetadata(metadata), metadata.Reason, digest);
            }, ct);
    }

    private static BillingDocumentMetadata CopyMetadata(BillingDocumentMetadata value) => new()
    {
        Kind = value.Kind,
        FileName = value.FileName,
        MediaType = value.MediaType,
        ByteLength = value.ByteLength,
        Sha256 = value.Sha256,
        IssuerName = value.IssuerName,
        IssuerReference = value.IssuerReference,
        IssuedOn = value.IssuedOn,
    };
}
