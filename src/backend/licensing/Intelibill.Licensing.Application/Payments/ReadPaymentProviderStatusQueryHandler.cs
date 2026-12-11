using ErrorOr;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Reads the provider configuration for a live Owner, Billing or Support administrator.</summary>
public sealed class ReadPaymentProviderStatusQueryHandler(IPaymentProviderRoutingStore store, IPaymentProviderRegistry registry,
    IPaymentGatewayResolver gateways)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<PaymentProviderStatus>> Handle(ReadPaymentProviderStatusQuery message, CancellationToken ct) =>
        store.InAuthorityAsync<PaymentProviderStatus>(message.Caller, false, async (_, token) =>
        {
            var current = await store.SelectedAsync(false, token);
            var served = current.Pin is { } pin && gateways.ForPin(pin) is not null;
            return new PaymentProviderStatus(1, current, served, registry.Profiles());
        }, ct);
#pragma warning restore CA1062
}
