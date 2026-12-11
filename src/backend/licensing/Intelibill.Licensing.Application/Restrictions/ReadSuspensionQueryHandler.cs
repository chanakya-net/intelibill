using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>One recorded suspension of an account, for Support or a Security Administrator.</summary>
public sealed class ReadSuspensionQueryHandler(ISuspensionStore store, ISubscriptionStatusStore transactions,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<SuspensionStatus>> Handle(ReadSuspensionQuery query, CancellationToken ct)
    {
        var (caller, account, id) = query;
        return transactions.InProviderTransactionAsync<SuspensionStatus>(async token =>
        {
            var authority = await SuspensionAuthority.LockProviderAndAuthorizeAsync(transactions, clocks.Session, caller, write: false,
                recentMfa: false, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await transactions.UseAccountAsync(account, token);
            return await store.ReadAsync(account, id, token) is { } saved
                ? await SuspensionStatuses.ReadAsync(store, saved, token) : Errors.Suspension.NotFound;
        }, ct);
    }
}
