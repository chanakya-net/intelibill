using ErrorOr;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Reads an order's attempt routing for a live Owner, Billing or Support administrator within the account scope.</summary>
public sealed class ReadPaymentRoutingQueryHandler(IPaymentProviderRoutingStore store, IPaymentProviderRegistry registry,
    IPaymentGatewayResolver gateways, IPaymentStore payments)
{
    public Task<ErrorOr<PaymentRoutingDetail>> Handle(ReadPaymentRoutingQuery message, CancellationToken ct)
    {
        var (caller, account, order) = message;
        return store.InAuthorityAsync<PaymentRoutingDetail>(caller, false, async (_, token) =>
        {
            await store.ScopeOrderAsync(account, order, token);
            var attempt = await payments.FindOrderAttemptAsync(account, order, token);
            var current = await store.SelectedAsync(false, token);
            var available = attempt is not null && gateways.ForPin(attempt.Pin) is not null;
            var blocker = attempt is null || available
                ? null
                : registry.Profiles().FirstOrDefault(p => p.Pin == attempt.Pin)?.Blocker ?? "MissingProfile";
            return new PaymentRoutingDetail(1, account, order, attempt?.AttemptId, attempt?.Pin, current, available, blocker);
        }, ct);
    }
}
