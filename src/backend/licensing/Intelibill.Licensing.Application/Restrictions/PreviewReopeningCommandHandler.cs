using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// What reopening a closed shop would restore, with the owner consents on record, for a Licensing Manager under the
/// account lock. Authority is re-read after the lock.
/// </summary>
public sealed class PreviewReopeningCommandHandler(IClosureStore closures, ISuspensionStore suspensions,
    ISubscriptionAccessFactsReader terms, ISubscriptionStatusStore scope, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<ReopeningImpact>> Handle(PreviewReopeningCommand command, CancellationToken ct)
    {
        var (caller, account, closure, shop) = command;
        return scope.InProviderTransactionAsync<ReopeningImpact>(async token =>
        {
            var authority = await ReopeningAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, false, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await scope.UseAccountAsync(account, token);
            await closures.LockAccountAsync(account, token);
            authority = await ReopeningAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, false, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            var target = await closures.ReadReopeningTargetAsync(account, closure, shop, token);
            if (target is null)
            {
                return Errors.Reopening.NotFound;
            }

            if (target.Reopened)
            {
                return Errors.Reopening.AlreadyReopened;
            }

            var impact = await ReopeningImpacts.ReadAsync(scope, terms, suspensions, clocks.Status, (account, target), token);
            return impact with { OwnerConsents = await closures.ListOwnerConsentsAsync(account, closure, shop, token) };
        }, ct);
    }
}
