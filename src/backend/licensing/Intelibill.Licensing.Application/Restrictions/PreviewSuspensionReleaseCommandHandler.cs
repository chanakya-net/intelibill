using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>What releasing a suspension would restore for each shop, for a Security Administrator, under the account lock.</summary>
public sealed class PreviewSuspensionReleaseCommandHandler(ISuspensionStore store, ISubscriptionAccessFactsReader terms,
    ISubscriptionStatusStore scope, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<ReleaseImpact>> Handle(PreviewSuspensionReleaseCommand command, CancellationToken ct)
    {
        var (caller, account, id) = command;
        return scope.InProviderTransactionAsync<ReleaseImpact>(async token =>
        {
            var authority = await SuspensionAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, write: true,
                recentMfa: false, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await scope.UseAccountAsync(account, token);
            await store.LockAccountAsync(account, token);
            var saved = await store.ReadAsync(account, id, token);
            if (saved is null)
            {
                return Errors.Suspension.NotFound;
            }

            if (await store.ReadReleaseAsync(account, id, token) is not null)
            {
                return Errors.Suspension.VersionConflict;
            }

            return await SuspensionReleaseImpacts.ReadAsync(store, terms, scope, clocks.Status, saved, token);
        }, ct);
    }
}
