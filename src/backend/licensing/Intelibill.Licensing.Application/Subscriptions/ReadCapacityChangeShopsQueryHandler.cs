using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>One page of the shops a quote froze, bound to its account, term and quote; never derived from the caller.</summary>
public sealed class ReadCapacityChangeShopsQueryHandler(IBillingDelegationAccess access, ICapacityChangeQuoteStore store)
{
    public Task<ErrorOr<CapacityChangeShopPageV1>> Handle(ReadCapacityChangeShopsQuery message, CancellationToken ct)
    {
        var (proof, account, term, quote, after) = message;
        return access.ExecuteAsync<CapacityChangeShopPageV1>(proof, async (_, token) =>
            await store.PageAsync(account, term, quote, after, token) is { } page
                ? page : Errors.Billing.CapacityChangeNotFound, ct);
    }
}
