using ErrorOr;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The provider read of a term's saved cancellation. Authority is <see cref="ProviderStatusAuthority"/>'s, re-read under
/// lock in the read's provider transaction; the detail is the merchant cancellation's saved-only view.
/// </summary>
public sealed class ReadSubscriptionCancellationQueryHandler(ISubscriptionStatusStore store, SubscriptionStatusClocks clocks,
    SubscriptionCancellationDetails cancellation)
{
    public Task<ErrorOr<SubscriptionCancellationDetailV1>> Handle(ReadSubscriptionCancellationQuery query, CancellationToken ct)
    {
        var (caller, account, term, after) = query;
        var sessionClock = clocks.Session;
        return store.InProviderTransactionAsync<SubscriptionCancellationDetailV1>(async token =>
        {
            var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            await store.UseAccountAsync(account, token);
            return await cancellation.ReadDetailAsync(account, term, after, grant.Value, savedOnly: true, token);
        }, ct);
    }
}
