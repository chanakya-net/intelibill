using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// What attaching a billing document to an accepted order would record; <paramref name="Metadata"/> is null when the
/// body was not readable JSON.
/// </summary>
public sealed record PreviewBillingDocumentUploadCommand(AdminSessionCaller Caller, Guid Account, Guid Order,
    BillingDocumentMetadata? Metadata)
{
    /// <summary>
    /// The caller's session and the document are never printed: a dispatched message can reach a log through its text.
    /// </summary>
    public override string ToString() => nameof(PreviewBillingDocumentUploadCommand);
}
