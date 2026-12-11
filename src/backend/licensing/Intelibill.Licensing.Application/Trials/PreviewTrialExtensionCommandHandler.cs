using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using static Intelibill.Licensing.Application.Trials.TrialExtensionFacts;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// Previews extending a shop's own unpaid trial, for a Licensing Manager (recent MFA is not needed to preview).
/// Authority is re-read after the account lock.
/// </summary>
public sealed class PreviewTrialExtensionCommandHandler(ITrialExtensionStore store, ISubscriptionAccessFactsReader reader,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<TrialExtensionPreviewV1>> Handle(PreviewTrialExtensionCommand command, CancellationToken ct)
    {
        var (caller, account, shop, draft) = command;
        return store.InTransactionAsync<TrialExtensionPreviewV1>(async token =>
        {
            if (await TrialExtensionAuthority.LockProviderAndAuthorizeAsync(store, clocks.Session, caller, false, token) is { } denied)
            {
                return denied;
            }

            if (draft is null || Parse(draft.EndsAt, draft.Reason, draft.ReviewReference) is not { } facts)
            {
                return Errors.TrialExtension.Invalid;
            }

            await store.EnterAsync(caller.AdminId, account, token);
            await store.LockAccountAsync(account, token);
            if (await TrialExtensionAuthority.LockProviderAndAuthorizeAsync(store, clocks.Session, caller, false, token) is { } expired)
            {
                return expired;
            }

            var version = await store.ReadVersionAsync(account, shop, token);
            return await TrialExtensionPreviews.ReadAsync(store, reader, clocks.Status, (account, shop, version), facts, token);
        }, ct);
    }
}
