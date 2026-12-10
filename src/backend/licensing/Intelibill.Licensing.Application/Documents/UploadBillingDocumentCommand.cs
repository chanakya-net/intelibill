using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// Attaches the first billing document to an accepted order: the upload's metadata, part file name and bytes.
/// </summary>
public sealed record UploadBillingDocumentCommand(AdminSessionCaller Caller, Guid Account, Guid Order,
    UploadBillingDocument Command, string? FileName, byte[] Content)
{
    /// <summary>
    /// The caller's session, the document and its bytes are never printed: a dispatched message can reach a log through
    /// its text.
    /// </summary>
    public override string ToString() => nameof(UploadBillingDocumentCommand);
}
