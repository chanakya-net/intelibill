using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using static Intelibill.Licensing.Application.Trials.TrialExtensionFacts;

namespace Intelibill.Licensing.Application.Trials;

public sealed class ExtendTrialHandler(ITrialExtensionStore store, ISubscriptionAccessFactsReader reader,
    TimeProvider lifecycleClock, TimeProvider sessionClock)
{
    public Task<ErrorOr<TrialExtensionPreviewV1>> PreviewAsync(AdminSessionCaller caller, Guid account, Guid shop,
        TrialExtensionDraftV1? draft, CancellationToken ct) => store.InTransactionAsync<TrialExtensionPreviewV1>(async token =>
    {
        if (await TrialExtensionAuthority.AuthorizeAsync(store, sessionClock, caller, false, token) is { } denied) return denied;
        if (draft is null || Parse(draft.EndsAt, draft.Reason, draft.ReviewReference) is not { } facts)
            return TrialExtensionErrors.Invalid;

        await store.EnterAsync(caller.AdminId, account, token);
        await store.LockAccountAsync(account, token);
        if (await TrialExtensionAuthority.AuthorizeAsync(store, sessionClock, caller, false, token) is { } expired) return expired;
        var version = await store.ReadVersionAsync(account, shop, token);
        return await TrialExtensionPreviews.ReadAsync(store, reader, lifecycleClock, account, shop, version, facts, token);
    }, ct);

    public Task<ErrorOr<TrialExtensionOutcome>> ExtendAsync(AdminSessionCaller caller, Guid account, Guid shop,
        ConfirmTrialExtensionV1? command, CancellationToken ct) => store.InTransactionAsync<TrialExtensionOutcome>(async token =>
    {
        if (await TrialExtensionAuthority.AuthorizeAsync(store, sessionClock, caller, true, token) is { } denied) return denied;
        if (command is not { Confirmed: true, CurrentVersion: >= 0, SourceHash: { Length: 64 } hash }
            || !hash.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
            || command.OperationKey == Guid.Empty || Parse(command.EndsAt, command.Reason, command.ReviewReference) is not { } facts)
            return TrialExtensionErrors.Invalid;

        var digest = Hash(TrialExtensionPolicy.Version, account, shop, command.OperationKey, command.CurrentVersion,
            hash, Format(facts.EndsAt), facts.Reason, facts.ReviewReference);
        await store.EnterAsync(caller.AdminId, account, token);
        await store.LockAccountAsync(account, token);
        await store.LockTrialAsync(shop, token);
        if (await TrialExtensionAuthority.AuthorizeAsync(store, sessionClock, caller, true, token) is { } expired) return expired;
        if (await store.ReadAsync(account, command.OperationKey, token) is { } previous)
            return previous.AdminId == caller.AdminId && previous.PayloadDigest == digest
                ? new TrialExtensionOutcome(previous.Result, Created: false) : TrialExtensionErrors.PayloadMismatch;

        var version = await store.ReadVersionAsync(account, shop, token);
        if (version != command.CurrentVersion) return TrialExtensionErrors.VersionConflict;
        var preview = await TrialExtensionPreviews.ReadAsync(store, reader, lifecycleClock, account, shop, version, facts, token);
        if (preview.IsError) return preview.Errors;
        if (preview.Value.SourceHash != hash) return TrialExtensionErrors.VersionConflict;

        var result = Result(preview.Value, command.OperationKey);
        await store.SaveAsync(new(result, caller.AdminId, caller.SessionId, digest),
            ParseEnd(result.PreviousEndsAt), facts.EndsAt, token);
        if (await TrialExtensionAuthority.AuthorizeAsync(store, sessionClock, caller, true, token) is { } lost) return lost;
        return new TrialExtensionOutcome(result, Created: true);
    }, ct);

    public Task<ErrorOr<TrialExtensionResultV1>> RecoverAsync(AdminSessionCaller caller, Guid account, Guid shop,
        Guid operationKey, CancellationToken ct) => store.InTransactionAsync<TrialExtensionResultV1>(async token =>
    {
        if (await TrialExtensionAuthority.AuthorizeAsync(store, sessionClock, caller, true, token) is { } denied) return denied;
        await store.EnterAsync(caller.AdminId, account, token);
        var receipt = await store.ReadAsync(account, operationKey, token);
        return receipt is not null && receipt.AdminId == caller.AdminId && receipt.Result.ShopId == shop
            ? receipt.Result : TrialExtensionErrors.OperationNotFound;
    }, ct);

    private static DateTimeOffset ParseEnd(string value) => Grants.ComplimentaryGrantFacts.ParseInstant(value)!.Value;

    private static TrialExtensionResultV1 Result(TrialExtensionPreviewV1 preview, Guid key) =>
        new(preview.AccountId, preview.ShopId, preview.ShopName, preview.TermId, preview.StartsAt, preview.OriginalEndsAt,
            preview.CurrentEndsAt, preview.EndsAt, preview.Reason, preview.ReviewReference, preview.CurrentVersion,
            preview.CurrentVersion + 1, preview.SourceHash, preview.EvaluatedAt, preview.AccountTrialCap,
            preview.AccountTrialCapReached, key, Guid.NewGuid());
}
