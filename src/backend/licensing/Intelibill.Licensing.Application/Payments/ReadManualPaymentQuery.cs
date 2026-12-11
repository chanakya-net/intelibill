using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// One accepted order's manual payment view: the order, its shops after a cursor, the receiving account and the receipts.
/// </summary>
public sealed record ReadManualPaymentQuery(AdminSessionCaller Caller, Guid Account, Guid Order, Guid? After)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadManualPaymentQuery);
}
