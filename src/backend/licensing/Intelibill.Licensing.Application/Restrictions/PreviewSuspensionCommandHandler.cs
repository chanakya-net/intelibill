using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>What suspending an account or a shop would affect, for a Security Administrator, under the account lock.</summary>
public sealed class PreviewSuspensionCommandHandler(ISuspensionStore store, ISubscriptionStatusStore transactions,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<SuspensionImpact>> Handle(PreviewSuspensionCommand command, CancellationToken ct)
    {
        var (caller, account, selection) = command;
        return transactions.InProviderTransactionAsync<SuspensionImpact>(async token =>
        {
            var authority = await SuspensionAuthority.LockProviderAndAuthorizeAsync(transactions, clocks.Session, caller, write: true,
                recentMfa: false, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await transactions.UseAccountAsync(account, token);
            if (selection is not { IsValid: true })
            {
                return Errors.Suspension.Invalid;
            }

            await store.LockAccountAsync(account, token);
            return await SuspensionImpacts.ReadAsync(store, account, selection, token);
        }, ct);
    }
}
