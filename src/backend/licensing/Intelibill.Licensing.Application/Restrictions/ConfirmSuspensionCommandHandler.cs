using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Suspends an account or a shop for a Security Administrator with recent MFA, from a preview whose version and impact
/// digest still hold under the account lock. Authority is re-read after the lock and again before commit.
/// </summary>
public sealed class ConfirmSuspensionCommandHandler(ISuspensionStore store, ISubscriptionStatusStore transactions,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<SuspensionOutcome>> Handle(ConfirmSuspensionCommand message, CancellationToken ct)
    {
        var (caller, account, command) = message;
        return transactions.InProviderTransactionAsync<SuspensionOutcome>(async token =>
        {
            var authority = await AuthorizeAsync(caller, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await transactions.UseAccountAsync(account, token);
            if (command is null || !SuspensionInput.Valid(command))
            {
                return Errors.Suspension.Invalid;
            }

            await store.LockAccountAsync(account, token);
            authority = await AuthorizeAsync(caller, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            return await SaveAsync(caller, account, command, token);
        }, ct);
    }

    private async Task<ErrorOr<SuspensionOutcome>> SaveAsync(AdminSessionCaller caller, Guid account,
        SuspendAccessCommand command, CancellationToken ct)
    {
        var digest = RestrictionDigests.Hash(command);
        if (await store.ReadOperationAsync(account, command.OperationKey, ct) is { } prior)
        {
            return prior.ActorId == caller.AdminId && prior.PayloadDigest == digest
                ? new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, prior, ct), false)
                : Errors.Suspension.PayloadMismatch;
        }

        var impact = await SuspensionImpacts.ReadAsync(store, account, new(command.Scope, command.ShopId), ct);
        if (impact.IsError)
        {
            return impact.Errors;
        }

        if (impact.Value.Version != command.ExpectedVersion || impact.Value.ImpactDigest != command.ImpactDigest)
        {
            return Errors.Suspension.VersionConflict;
        }

        if (impact.Value.AlreadySuspended)
        {
            return Errors.Suspension.AlreadySuspended;
        }

        var now = EntitlementSnapshotsV1.Instant(clocks.Status);
        var effective = command.EffectiveAt?.ToUniversalTime() ?? now;
        if (effective < now)
        {
            return Errors.Suspension.Invalid;
        }

        var saved = new SavedSuspension(Guid.NewGuid(), account, command.ShopId, impact.Value.Version + 1, command.Mode!,
            effective, command.CustomerExplanation!.Trim(), command.InternalReason!.Trim(), command.ReviewReference!.Trim(),
            caller.AdminId, caller.SessionId, now, command.OperationKey, digest);
        await store.SaveAsync(saved, impact.Value.Shops, ct);
        var authority = await AuthorizeAsync(caller, ct);
        if (authority.IsError)
        {
            return authority.Errors;
        }

        return new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, saved, ct), true);
    }

    private Task<ErrorOr<DateTimeOffset>> AuthorizeAsync(AdminSessionCaller caller, CancellationToken ct) =>
        SuspensionAuthority.LockProviderAndAuthorizeAsync(transactions, clocks.Session, caller, write: true, recentMfa: true, ct);
}
