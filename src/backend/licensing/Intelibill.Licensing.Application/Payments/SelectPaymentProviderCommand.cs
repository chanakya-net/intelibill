using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// The selection of the provider profile new payment attempts use; <paramref name="Request"/> is null when the body was
/// not readable JSON.
/// </summary>
public sealed record SelectPaymentProviderCommand(AdminSessionCaller Caller, SelectPaymentProvider? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(SelectPaymentProviderCommand);
}
