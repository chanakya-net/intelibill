using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>The provider profile new payment attempts use, and the profiles that can be selected.</summary>
public sealed record ReadPaymentProviderStatusQuery(AdminSessionCaller Caller)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadPaymentProviderStatusQuery);
}
