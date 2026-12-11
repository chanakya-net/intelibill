using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// The metadata refusals, accepted order and digests that the billing document previews, uploads and corrections share.
/// </summary>
internal static class BillingDocumentRules
{
    internal const string UploadPolicy = "billing-document/1";

    internal static Error? MetadataRefusal(BillingDocumentMetadata value, DateTimeOffset now)
    {
        if (value.ByteLength > BillingDocumentMetadataValidator.MaxBytes)
        {
            return Errors.BillingDocument.TooLarge;
        }

        if (value.MediaType != BillingDocumentMetadataValidator.PdfMediaType)
        {
            return Errors.BillingDocument.MediaTypeUnsupported;
        }

        return value.IssuedOn > DateOnly.FromDateTime(BillingCalendar.LocalStart(now))
            ? Errors.BillingDocument.Invalid : null;
    }

    internal static async Task<BillingDocumentOrder?> AcceptedOrderAsync(ICheckoutOrderStore orders, Guid account, Guid order,
        CancellationToken ct)
    {
        var quote = (await orders.FindAsync(account, order, false, ct))?.Quote;
        return quote?.Acceptance is { } accepted
            ? new(quote.PlanName, quote.Period, quote.AmountPaise, quote.Currency, accepted.AcceptedAt, quote.Revision,
                quote.SnapshotHash)
            : null;
    }

    internal static string UploadPreviewDigest(Guid account, Guid order, BillingDocumentOrder accepted,
        BillingDocumentMetadata metadata) =>
        CheckoutOrdersV1.Digest(UploadPolicy, "preview", account, order, accepted.Revision, accepted.SnapshotHash,
            MetadataDigest(metadata));

    internal static string SupersedePreviewDigest(Guid account, Guid order, BillingDocumentOrder accepted,
        BillingDocumentVersionView predecessor, SupersedeBillingDocumentMetadata metadata) =>
        CheckoutOrdersV1.Digest(BillingDocumentsV1.Policy, "supersede-preview", account, order, accepted.Revision,
            accepted.SnapshotHash, predecessor.DocumentId, predecessor.VersionId, predecessor.Version,
            metadata.Reason, MetadataDigest(metadata));

    internal static string MetadataDigest(BillingDocumentMetadata value) => CheckoutOrdersV1.Digest(value.Kind, value.FileName,
        value.MediaType, value.ByteLength, value.Sha256, value.IssuerName, value.IssuerReference, value.IssuedOn);
}
