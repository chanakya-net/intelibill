using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// The payment confirmation download answer, shared by the provider and the merchant-delegated document routes.
/// </summary>
internal static class AdminPaymentConfirmationEndpoints
{
    internal static IResult Attachment(HttpContext context, PaymentConfirmationDocument document, Guid id)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers[PaymentConfirmationsV1.AttachmentIdHeader] = id.ToString("D");
        return Results.File(document.Content, PaymentConfirmationsV1.MediaType, PaymentConfirmationsV1.FileName(id, document.Reference));
    }
}
