using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class MerchantBillingClient : IMerchantPaymentConfirmations
{
    public Task<ErrorOr<PaymentConfirmationV1[]>> ListConfirmationsAsync(
        MerchantBillingCaller caller,
        Guid account,
        Guid order,
        Guid? after,
        CancellationToken ct) =>
        RunAsync<PaymentConfirmationV1[]>(caller, new(CheckoutPaymentsV1.Confirmations, HttpMethod.Get,
            CheckoutPaymentsV1.ConfirmationsPath(account, order, after), account, []), PaymentConfirmationsV1.MaxListBytes,
            async (response, token) =>
            {
                var rows = await ReadJsonAsync<PaymentConfirmationV1[]>(response, token);
                return rows is { Length: <= PaymentConfirmationsV1.PageSize }
                    && rows.All(row => PaymentConfirmationsV1.IsValid(row, account, order)) &&
                    rows.Select(row => row.ConfirmationId).Distinct().Count() == rows.Length
                    ? rows : Unavailable("InvalidConfirmationList");
            }, ct);

    public Task<ErrorOr<MerchantBillingDocument>> DownloadConfirmationAsync(
        MerchantBillingCaller caller,
        Guid account,
        Guid order,
        Guid id,
        CancellationToken ct) =>
        RunAsync<MerchantBillingDocument>(caller, new(CheckoutPaymentsV1.ConfirmationDocument, HttpMethod.Get,
            CheckoutPaymentsV1.ConfirmationDocumentPath(account, order, id), account, []), PaymentConfirmationsV1.MaxDocumentBytes,
            async (response, token) => IsValidDocument(response, id)
                ? new MerchantBillingDocument(await response.Content.ReadAsByteArrayAsync(token), ReadFileName(response)!)
                : Unavailable("InvalidConfirmationDocument"), ct, "text/plain");

    internal static bool IsValidDocument(HttpResponseMessage response, Guid id) =>
        response.Content.Headers.ContentType?.MediaType == "text/plain" &&
        string.Equals(response.Content.Headers.ContentType.CharSet, "utf-8", StringComparison.OrdinalIgnoreCase) &&
        response.Content.Headers.ContentLength is > 0 and <= PaymentConfirmationsV1.MaxDocumentBytes &&
        response.Content.Headers.ContentDisposition is { DispositionType: "attachment" } disposition &&
        AttachmentMatches(response, id, disposition.FileNameStar ?? disposition.FileName?.Trim('"')) &&
        response.Headers.CacheControl?.NoStore == true &&
        response.Headers.TryGetValues(
            "X-Content-Type-Options",
            out var values) && values.SequenceEqual(["nosniff"], StringComparer.Ordinal);

    private static string? ReadFileName(HttpResponseMessage response) =>
        response.Content.Headers.ContentDisposition is { } d ? d.FileNameStar ?? d.FileName?.Trim('"') : null;

    private static bool AttachmentMatches(HttpResponseMessage response, Guid id, string? file)
    {
        if (file == PaymentConfirmationsV1.FileName(id))
        {
            return true;
        }

        const string prefix = "payment-confirmation-";
        return file is not null && file.StartsWith(prefix, StringComparison.Ordinal) && file.EndsWith(".txt", StringComparison.Ordinal) &&
            file.Length == prefix.Length + 13 + 4 && BusinessReferences.IsValid(file[prefix.Length..^4], "RCT") &&
            response.Headers.TryGetValues(PaymentConfirmationsV1.AttachmentIdHeader, out var ids) &&
            ids.SequenceEqual([id.ToString("D")], StringComparer.Ordinal);
    }
}
