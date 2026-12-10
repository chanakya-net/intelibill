using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed class SuspendAccessHandler(ISuspensionStore store, ISubscriptionStatusStore transactions,
    TimeProvider lifecycleClock, TimeProvider sessionClock)
{
    public Task<ErrorOr<SuspensionImpact>> PreviewAsync(AdminSessionCaller caller, Guid account,
        SuspensionSelection? selection, CancellationToken ct) => InScopeAsync<SuspensionImpact>(caller, account, true, false,
        async token =>
        {
            if (selection is not { IsValid: true }) return SuspensionErrors.Invalid;
            await store.LockAccountAsync(account, token);
            return await SuspensionImpacts.ReadAsync(store, account, selection, token);
        }, ct);

    public Task<ErrorOr<SuspensionOutcome>> SuspendAsync(AdminSessionCaller caller, Guid account,
        SuspendAccessCommand? command, CancellationToken ct) => InScopeAsync<SuspensionOutcome>(caller, account, true, true,
        async token =>
        {
            if (command is null || !SuspensionInput.Valid(command)) return SuspensionErrors.Invalid;
            await store.LockAccountAsync(account, token);
            var authority = await AuthorizeAsync(caller, true, true, token);
            if (authority.IsError) return authority.Errors;
            return await SaveAsync(caller, account, command, token);
        }, ct);

    public Task<ErrorOr<SuspensionStatus>> ReadAsync(AdminSessionCaller caller, Guid account, Guid id, CancellationToken ct) =>
        InScopeAsync<SuspensionStatus>(caller, account, false, false, async token =>
            await store.ReadAsync(account, id, token) is { } saved
                ? await SuspensionStatuses.ReadAsync(store, saved, token) : SuspensionErrors.Missing, ct);

    public Task<ErrorOr<SuspensionStatus[]>> ListAsync(AdminSessionCaller caller, Guid account, CancellationToken ct) =>
        InScopeAsync<SuspensionStatus[]>(caller, account, false, false, async token =>
        {
            if (await store.ReadAccountNameAsync(account, token) is null) return SuspensionErrors.Missing;
            var results = new List<SuspensionStatus>();
            foreach (var saved in await store.ListAsync(account, token))
                results.Add(await SuspensionStatuses.ReadAsync(store, saved, token));
            return results.ToArray();
        }, ct);

    private async Task<ErrorOr<SuspensionOutcome>> SaveAsync(AdminSessionCaller caller, Guid account,
        SuspendAccessCommand command, CancellationToken ct)
    {
        var digest = RestrictionDigests.Hash(command);
        if (await store.ReadOperationAsync(account, command.OperationKey, ct) is { } prior)
            return prior.ActorId == caller.AdminId && prior.PayloadDigest == digest
                ? new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, prior, ct), false) : SuspensionErrors.PayloadMismatch;

        var impact = await SuspensionImpacts.ReadAsync(store, account, new(command.Scope, command.ShopId), ct);
        if (impact.IsError) return impact.Errors;
        if (impact.Value.Version != command.ExpectedVersion || impact.Value.ImpactDigest != command.ImpactDigest)
            return SuspensionErrors.Conflict;
        if (impact.Value.AlreadySuspended) return SuspensionErrors.AlreadySuspended;

        var now = EntitlementSnapshotsV1.Instant(lifecycleClock);
        var effective = command.EffectiveAt?.ToUniversalTime() ?? now;
        if (effective < now) return SuspensionErrors.Invalid;
        var saved = new SavedSuspension(Guid.NewGuid(), account, command.ShopId, impact.Value.Version + 1, command.Mode!,
            effective, command.CustomerExplanation!.Trim(), command.InternalReason!.Trim(), command.ReviewReference!.Trim(),
            caller.AdminId, caller.SessionId, now, command.OperationKey, digest);
        await store.SaveAsync(saved, impact.Value.Shops, ct);
        var authority = await AuthorizeAsync(caller, true, true, ct);
        if (authority.IsError) return authority.Errors;
        return new SuspensionOutcome(await SuspensionStatuses.ReadAsync(store, saved, ct), true);
    }

    internal Task<ErrorOr<T>> InScopeAsync<T>(AdminSessionCaller caller, Guid account, bool write, bool recentMfa,
        Func<CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct) =>
        transactions.InProviderTransactionAsync<T>(async token =>
        {
            var authority = await SuspensionAuthority.AuthorizeAsync(transactions, sessionClock, caller, write, recentMfa, token);
            if (authority.IsError) return authority.Errors;
            await transactions.UseAccountAsync(account, token);
            return await operation(token);
        }, ct);

    internal Task<ErrorOr<DateTimeOffset>> AuthorizeAsync(AdminSessionCaller caller, bool write, bool recentMfa,
        CancellationToken ct) => SuspensionAuthority.AuthorizeAsync(transactions, sessionClock, caller, write, recentMfa, ct);
}
