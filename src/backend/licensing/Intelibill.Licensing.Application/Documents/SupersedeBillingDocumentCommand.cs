using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// Replaces an order's latest billing document with a corrected version: the correction's metadata, part file name and
/// bytes.
/// </summary>
public sealed record SupersedeBillingDocumentCommand(AdminSessionCaller Caller, Guid Account, Guid Order, Guid Predecessor,
    SupersedeBillingDocument Command, string? FileName, byte[] Content)
{
    /// <summary>
    /// The caller's session, the document and its bytes are never printed: a dispatched message can reach a log through
    /// its text.
    /// </summary>
    public override string ToString() => nameof(SupersedeBillingDocumentCommand);
}
