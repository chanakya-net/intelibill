using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// Attaches the first billing document to an accepted order under live payment authority and recent MFA. The bytes must
/// be the PDF the reviewed preview described; an exact replay answers with the saved version.
/// </summary>
public sealed class UploadBillingDocumentCommandHandler(IManualPaymentStore authority, ICheckoutOrderStore orders,
    IBillingDocumentStore documents, UploadBillingDocumentValidator uploadValidator, CheckoutClock clock)
{
    public Task<ErrorOr<BillingDocumentUpload>> Handle(UploadBillingDocumentCommand message, CancellationToken ct)
    {
        var (caller, account, order, command, partFileName, bytes) = message;
        return authority.InManualScopeAsync<BillingDocumentUpload>(caller, (account, order), true, true, (mfa, token) =>
            SaveAsync(caller, (account, order), command, (partFileName, bytes), mfa, token), ct);
    }

    private async Task<ErrorOr<BillingDocumentUpload>> SaveAsync(
        AdminSessionCaller caller,
        (Guid Account, Guid Order) target,
        UploadBillingDocument command,
        (string? PartFileName, byte[] Bytes) upload,
        DateTimeOffset mfa,
        CancellationToken ct)
    {
        var (account, order) = target;
        var (partFileName, bytes) = upload;
        var now = clock.Time.GetUtcNow();
        if (BillingDocumentRules.MetadataRefusal(command, now) is { } refusal)
        {
            return refusal;
        }

        if (!uploadValidator.Validate(command).IsValid)
        {
            return Errors.BillingDocument.Invalid;
        }

        if (!PdfStructure.HasEnvelope(bytes))
        {
            return Errors.BillingDocument.ContentInvalid;
        }

        if (bytes.Length != command.ByteLength || command.FileName != partFileName
            || Convert.ToHexStringLower(SHA256.HashData(bytes)) != command.Sha256)
        {
            return Errors.BillingDocument.ContentMismatch;
        }

        var hash = CheckoutOrdersV1.Digest(BillingDocumentRules.UploadPolicy, "upload", account, order, command.OperationKey,
            command.PreviewDigest, command.Confirmed, BillingDocumentRules.MetadataDigest(command));
        var existing = await documents.FindOperationAsync(account, command.OperationKey, ct);
        if (existing is not null)
        {
            return Replay(existing, caller, order, hash);
        }

        var accepted = await BillingDocumentRules.AcceptedOrderAsync(orders, account, order, ct);
        if (accepted is null)
        {
            return Errors.BillingDocument.OrderNotFound;
        }

        if (await documents.FindLatestAsync(account, order, ct) is not null)
        {
            return Errors.BillingDocument.AlreadyAttached;
        }

        if (command.PreviewDigest != BillingDocumentRules.UploadPreviewDigest(account, order, accepted, command))
        {
            return Errors.BillingDocument.PreviewStale;
        }

        var view = new BillingDocumentVersionView(account, order, Guid.NewGuid(), Guid.NewGuid(), 1, null, command.Kind,
            command.FileName, command.MediaType, command.ByteLength, command.Sha256, command.IssuerName, command.IssuerReference,
            command.IssuedOn, command.OperationKey, caller.AdminId, mfa, now);
        if (await documents.InsertAsync(new(view, hash), caller.SessionId, bytes, ct))
        {
            // Read the committed representation, including PostgreSQL's timestamp precision, for exact replay.
            var stored = await documents.FindOperationAsync(account, command.OperationKey, ct);
            return new BillingDocumentUpload(stored!.View, true);
        }
        existing = await documents.FindOperationAsync(account, command.OperationKey, ct);
        return existing is null ? Errors.BillingDocument.AlreadyAttached : Replay(existing, caller, order, hash);
    }

    private static ErrorOr<BillingDocumentUpload> Replay(StoredBillingDocument saved, AdminSessionCaller caller, Guid order, string hash) =>
        saved.View.OrderId == order && saved.View.Version == 1 && saved.View.UploadedBy == caller.AdminId && saved.PayloadHash == hash
            ? new BillingDocumentUpload(saved.View, false) : Errors.BillingDocument.PayloadMismatch;
}
