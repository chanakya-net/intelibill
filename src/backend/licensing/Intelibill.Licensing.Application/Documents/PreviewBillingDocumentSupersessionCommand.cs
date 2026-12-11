using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>
/// What correcting an order's latest billing document would record; <paramref name="Metadata"/> is null when the body
/// was not readable JSON.
/// </summary>
public sealed record PreviewBillingDocumentSupersessionCommand(AdminSessionCaller Caller, Guid Account, Guid Order, Guid Predecessor,
    SupersedeBillingDocumentMetadata? Metadata)
{
    /// <summary>
    /// The caller's session and the document are never printed: a dispatched message can reach a log through its text.
    /// </summary>
    public override string ToString() => nameof(PreviewBillingDocumentSupersessionCommand);
}
