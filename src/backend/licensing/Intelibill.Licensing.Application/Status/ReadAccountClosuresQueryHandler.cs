using ErrorOr;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The provider closures read. Authority is <see cref="ProviderStatusAuthority"/>'s, re-read under lock in the read's
/// provider transaction; no merchant business data is read.
/// </summary>
public sealed class ReadAccountClosuresQueryHandler(ISubscriptionStatusStore store, SubscriptionStatusClocks clocks,
    IClosureStore closures)
{
    public Task<ErrorOr<ProviderClosureV1[]>> Handle(ReadAccountClosuresQuery query, CancellationToken ct)
    {
        var (caller, account) = query;
        var sessionClock = clocks.Session;
        return store.InProviderTransactionAsync<ProviderClosureV1[]>(async token =>
        {
            var grant = await ProviderStatusAuthority.LockAndAuthorizeAsync(store, sessionClock, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            await store.UseAccountAsync(account, token);
            return await closures.ReadProviderClosuresAsync(account, token);
        }, ct);
    }
}
