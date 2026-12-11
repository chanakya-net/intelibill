using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>Reads the bytes of an invoice version of an order its actor may access, refusing bytes that fail their digest.</summary>
public sealed class ReadCustomerBillingDocumentContentQueryHandler(IBillingDelegationAccess access,
    ICheckoutOrderStore orders, IBillingDocumentStore documents)
{
    public Task<ErrorOr<BillingDocumentContent>> Handle(ReadCustomerBillingDocumentContentQuery message, CancellationToken ct)
    {
        var (proof, account, order, version) = message;
        return access.ExecuteAsync<BillingDocumentContent>(proof, async (_, token) =>
            await orders.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await ReadContentAsync(account, order, version, token) : Errors.Billing.AccountAccessDenied, ct);
    }

    private async Task<ErrorOr<BillingDocumentContent>> ReadContentAsync(Guid account, Guid order, Guid version,
        CancellationToken ct)
    {
        var stored = await documents.FindContentAsync(account, order, version, ct);
        if (stored is null)
        {
            return Errors.Billing.DocumentNotFound;
        }

        if (!MatchesIntegrity(stored, account, order, version))
        {
            return Errors.Billing.DocumentIntegrityFailed;
        }

        return new BillingDocumentContent(stored.View.VersionId, stored.View.Sha256, stored.Content);
    }

    private static bool MatchesIntegrity(StoredBillingDocumentContent stored, Guid account, Guid order, Guid version)
    {
        var view = stored.View;
        var bytes = stored.Content;
        return view.AccountId == account && view.OrderId == order && view.VersionId == version &&
            view.Kind == BillingDocumentsV1.AccountingInvoice && view.MediaType == BillingDocumentsV1.MediaType &&
            bytes.Length is > 0 and <= BillingDocumentsV1.MaxDocumentBytes &&
            bytes.Length == view.ByteLength &&
            bytes.AsSpan().StartsWith("%PDF-"u8) &&
            Convert.ToHexStringLower(SHA256.HashData(bytes)) == view.Sha256;
    }
}
