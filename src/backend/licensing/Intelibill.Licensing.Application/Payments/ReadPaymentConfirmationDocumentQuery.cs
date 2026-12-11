using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>One payment confirmation of an order, rendered as its downloadable document.</summary>
public sealed record ReadPaymentConfirmationDocumentQuery(AdminSessionCaller Caller, Guid Account, Guid Order, Guid Id)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadPaymentConfirmationDocumentQuery);
}
