using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed class ReleaseSuspensionHandler(ISuspensionStore store, SuspendAccessHandler access,
    ISubscriptionAccessFactsReader terms, ISubscriptionStatusStore scope, TimeProvider clock)
{
    public Task<ErrorOr<ReleaseImpact>> PreviewAsync(AdminSessionCaller caller, Guid account, Guid id, CancellationToken ct) =>
        access.InScopeAsync<ReleaseImpact>(caller, account, true, false, async token =>
        {
            await store.LockAccountAsync(account, token);
            var saved = await store.ReadAsync(account, id, token);
            if (saved is null) return SuspensionErrors.Missing;
            if (await store.ReadReleaseAsync(account, id, token) is not null) return SuspensionErrors.Conflict;
            return await SuspensionReleaseImpacts.ReadAsync(store, terms, scope, clock, saved, token);
        }, ct);

    public Task<ErrorOr<SuspensionOutcome>> ReleaseAsync(AdminSessionCaller caller, Guid account, Guid id,
        ReleaseSuspensionCommand? command, CancellationToken ct) =>
        access.InScopeAsync<SuspensionOutcome>(caller, account, true, true, async token =>
        {
            if (command is null || !SuspensionInput.Valid(command)) return SuspensionErrors.InvalidRelease;
            await store.LockAccountAsync(account, token);
            var proof = await access.AuthorizeAsync(caller, true, true, token);
            if (proof.IsError) return proof.Errors;
            return await SaveAsync(caller, account, id, command, proof.Value, token);
        }, ct);

    private async Task<ErrorOr<SuspensionOutcome>> SaveAsync(AdminSessionCaller caller, Guid account, Guid id,
        ReleaseSuspensionCommand command, DateTimeOffset mfaAt, CancellationToken ct)
    {
        var saved = await store.ReadAsync(account, id, ct);
        if (saved is null) return SuspensionErrors.Missing;
        var digest = RestrictionDigests.Hash(new { id, command });
        if (await store.ReadReleaseOperationAsync(account, command.OperationKey, ct) is { } prior)
            return prior.ReleasedBy == caller.AdminId && prior.PayloadDigest == digest
                ? new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, saved, ct), false) : SuspensionErrors.PayloadMismatch;

        if (saved.Version != command.ExpectedVersion || await store.ReadReleaseAsync(account, id, ct) is not null)
            return SuspensionErrors.Conflict;
        var impact = await SuspensionReleaseImpacts.ReadAsync(store, terms, scope, clock, saved, ct);
        if (impact.ImpactDigest != command.ImpactDigest || impact.EvaluatedAt < saved.RecordedAt)
            return SuspensionErrors.Conflict;

        await store.ReleaseAsync(saved, new SavedRelease(Guid.NewGuid(), id, account, saved.Version + 1,
            impact.EvaluatedAt, caller.AdminId, caller.SessionId, mfaAt, command.Reason!.Trim(),
            command.OperationKey, digest), impact.Shops, ct);
        var authority = await access.AuthorizeAsync(caller, true, true, ct);
        if (authority.IsError) return authority.Errors;
        return new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, saved, ct), true);
    }
}
