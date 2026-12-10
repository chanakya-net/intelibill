using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Registrations;

/// <summary>
/// A shop registration delivered by the merchant, with the body <paramref name="Digest"/> its verified registration
/// assertion names.
/// </summary>
public sealed record ReceiveShopRegistrationCommand(ShopRegistrationV1 Shop, string Digest)
{
    /// <summary>The shop and the digest are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReceiveShopRegistrationCommand);
}
