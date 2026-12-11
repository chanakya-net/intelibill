using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Releases a suspension for a Security Administrator with recent MFA, from a preview whose version and impact digest
/// still hold under the account lock. Authority is re-read after the lock and again before commit.
/// </summary>
public sealed class ConfirmSuspensionReleaseCommandHandler(ISuspensionStore store, ISubscriptionAccessFactsReader terms,
    ISubscriptionStatusStore scope, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<SuspensionOutcome>> Handle(ConfirmSuspensionReleaseCommand message, CancellationToken ct)
    {
        var (caller, account, id, command) = message;
        return scope.InProviderTransactionAsync<SuspensionOutcome>(async token =>
        {
            var authority = await AuthorizeAsync(caller, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await scope.UseAccountAsync(account, token);
            if (command is null || !SuspensionInput.Valid(command))
            {
                return Errors.Suspension.InvalidRelease;
            }

            await store.LockAccountAsync(account, token);
            var proof = await AuthorizeAsync(caller, token);
            if (proof.IsError)
            {
                return proof.Errors;
            }

            return await SaveAsync(caller, account, id, command, proof.Value, token);
        }, ct);
    }

    private async Task<ErrorOr<SuspensionOutcome>> SaveAsync(AdminSessionCaller caller, Guid account, Guid id,
        ReleaseSuspensionCommand command, DateTimeOffset mfaAt, CancellationToken ct)
    {
        var saved = await store.ReadAsync(account, id, ct);
        if (saved is null)
        {
            return Errors.Suspension.NotFound;
        }
        // The member names id and command are part of the payload digest.
        var digest = RestrictionDigests.Hash(new { id, command });
        if (await store.ReadReleaseOperationAsync(account, command.OperationKey, ct) is { } prior)
        {
            return prior.ReleasedBy == caller.AdminId && prior.PayloadDigest == digest
                ? new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, saved, ct), false)
                : Errors.Suspension.PayloadMismatch;
        }

        if (saved.Version != command.ExpectedVersion || await store.ReadReleaseAsync(account, id, ct) is not null)
        {
            return Errors.Suspension.VersionConflict;
        }

        var impact = await SuspensionReleaseImpacts.ReadAsync(store, terms, scope, clocks.Status, saved, ct);
        if (impact.ImpactDigest != command.ImpactDigest || impact.EvaluatedAt < saved.RecordedAt)
        {
            return Errors.Suspension.VersionConflict;
        }

        await store.ReleaseAsync(saved, new SavedRelease(Guid.NewGuid(), id, account, saved.Version + 1,
            impact.EvaluatedAt, caller.AdminId, caller.SessionId, mfaAt, command.Reason!.Trim(),
            command.OperationKey, digest), impact.Shops, ct);
        var authority = await AuthorizeAsync(caller, ct);
        if (authority.IsError)
        {
            return authority.Errors;
        }

        return new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, saved, ct), true);
    }

    private Task<ErrorOr<DateTimeOffset>> AuthorizeAsync(AdminSessionCaller caller, CancellationToken ct) =>
        SuspensionAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, write: true, recentMfa: true, ct);
}
