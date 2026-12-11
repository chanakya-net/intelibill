using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// Replaces an order's latest billing document with a corrected version under live payment authority and recent MFA. The
/// predecessor must still be the latest version; an exact replay answers with the saved version.
/// </summary>
public sealed class SupersedeBillingDocumentCommandHandler(IManualPaymentStore authority, ICheckoutOrderStore orders,
    IBillingDocumentStore documents, SupersedeBillingDocumentValidator supersedeValidator, CheckoutClock clock)
{
    public Task<ErrorOr<BillingDocumentUpload>> Handle(SupersedeBillingDocumentCommand message, CancellationToken ct)
    {
        var (caller, account, order, predecessorId, command, partFileName, bytes) = message;
        return authority.InManualScopeAsync<BillingDocumentUpload>(caller, (account, order), true, true,
            (mfa, token) => SaveAsync(caller, (account, order, predecessorId), command, (partFileName, bytes), mfa, token), ct);
    }

    private async Task<ErrorOr<BillingDocumentUpload>> SaveAsync(
        AdminSessionCaller caller,
        (Guid Account, Guid Order, Guid PredecessorId) target,
        SupersedeBillingDocument command,
        (string? PartFileName, byte[] Bytes) upload,
        DateTimeOffset mfa,
        CancellationToken ct)
    {
        var (account, order, predecessorId) = target;
        var (partFileName, bytes) = upload;
        var now = clock.Time.GetUtcNow();
        if (BillingDocumentRules.MetadataRefusal(command, now) is { } refusal)
        {
            return refusal;
        }

        if (!supersedeValidator.Validate(command).IsValid)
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

        var hash = PayloadHash(account, order, predecessorId, command);
        var existing = await documents.FindOperationAsync(account, command.OperationKey, ct);
        if (existing is not null)
        {
            return Replay(existing, caller, order, predecessorId, hash);
        }

        var accepted = await BillingDocumentRules.AcceptedOrderAsync(orders, account, order, ct);
        if (accepted is null)
        {
            return Errors.BillingDocument.OrderNotFound;
        }

        var predecessor = await documents.FindVersionAsync(account, order, predecessorId, ct);
        if (predecessor is null)
        {
            return Errors.BillingDocument.PredecessorNotFound;
        }

        var latest = await documents.FindLatestAsync(account, order, ct);
        if (latest is null || latest.VersionId != predecessor.VersionId)
        {
            return Errors.BillingDocument.PredecessorStale;
        }

        if (command.PreviewDigest != BillingDocumentRules.SupersedePreviewDigest(account, order, accepted, predecessor, command))
        {
            return Errors.BillingDocument.PreviewStale;
        }

        var view = new BillingDocumentVersionView(account, order, predecessor.DocumentId, Guid.NewGuid(),
            predecessor.Version + 1, predecessor.VersionId, command.Kind, command.FileName, command.MediaType,
            command.ByteLength, command.Sha256, command.IssuerName, command.IssuerReference, command.IssuedOn,
            command.OperationKey, caller.AdminId, mfa, now, command.Reason);
        if (await documents.InsertAsync(new(view, hash), caller.SessionId, bytes, ct))
        {
            var stored = await documents.FindOperationAsync(account, command.OperationKey, ct);
            return new BillingDocumentUpload(stored!.View, true);
        }
        existing = await documents.FindOperationAsync(account, command.OperationKey, ct);
        return existing is null
            ? Errors.BillingDocument.PredecessorStale
            : Replay(existing, caller, order, predecessorId, hash);
    }

    private static ErrorOr<BillingDocumentUpload> Replay(StoredBillingDocument saved, AdminSessionCaller caller,
        Guid order, Guid predecessorId, string hash) =>
        saved.View.OrderId == order && saved.View.SupersedesVersionId == predecessorId
            && saved.View.UploadedBy == caller.AdminId && saved.PayloadHash == hash
            ? new BillingDocumentUpload(saved.View, false)
            : Errors.BillingDocument.PayloadMismatch;

    private static string PayloadHash(Guid account, Guid order, Guid predecessorId, SupersedeBillingDocument command) =>
        CheckoutOrdersV1.Digest(BillingDocumentsV1.Policy, "supersede", account, order, predecessorId,
            command.OperationKey, command.PreviewDigest, command.Confirmed, command.Reason,
            BillingDocumentRules.MetadataDigest(command));
}
