using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>Every recorded suspension of an account, for Support or a Security Administrator.</summary>
public sealed class ListSuspensionsQueryHandler(ISuspensionStore store, ISubscriptionStatusStore transactions,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<SuspensionStatus[]>> Handle(ListSuspensionsQuery query, CancellationToken ct)
    {
        var (caller, account) = query;
        return transactions.InProviderTransactionAsync<SuspensionStatus[]>(async token =>
        {
            var authority = await SuspensionAuthority.LockProviderAndAuthorizeAsync(transactions, clocks.Session, caller, write: false,
                recentMfa: false, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await transactions.UseAccountAsync(account, token);
            if (await store.ReadAccountNameAsync(account, token) is null)
            {
                return Errors.Suspension.NotFound;
            }

            var results = new List<SuspensionStatus>();
            foreach (var saved in await store.ListAsync(account, token))
            {
                results.Add(await SuspensionStatuses.ReadAsync(store, saved, token));
            }

            return results.ToArray();
        }, ct);
    }
}
