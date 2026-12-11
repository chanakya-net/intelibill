using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using static Intelibill.Licensing.Application.Trials.TrialExtensionFacts;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// Extends a shop's own unpaid trial to a later end for a Licensing Manager with recent MFA. Authority is re-read after
/// the account and trial locks and again before commit; a committed replay precedes every version check.
/// </summary>
public sealed class ExtendTrialCommandHandler(ITrialExtensionStore store, ISubscriptionAccessFactsReader reader,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<TrialExtensionOutcome>> Handle(ExtendTrialCommand message, CancellationToken ct)
    {
        var (caller, account, shop, command) = message;
        return store.InTransactionAsync<TrialExtensionOutcome>(token => ExtendAsync(caller, account, shop, command, token), ct);
    }

    private async Task<ErrorOr<TrialExtensionOutcome>> ExtendAsync(AdminSessionCaller caller, Guid account, Guid shop,
        ConfirmTrialExtensionV1? command, CancellationToken token)
    {
        if (await TrialExtensionAuthority.LockProviderAndAuthorizeAsync(
            store,
            clocks.Session,
            caller,
            true,
            token) is { } denied)
        {
            return denied;
        }

        if (command is not { Confirmed: true, CurrentVersion: >= 0, SourceHash: { Length: 64 } hash }
            || !hash.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
            || command.OperationKey == Guid.Empty || Parse(command.EndsAt, command.Reason, command.ReviewReference) is not { } facts)
        {
            return Errors.TrialExtension.Invalid;
        }

        var digest = Hash(TrialExtensionPolicy.Version, account, shop, command.OperationKey, command.CurrentVersion,
            hash, Format(facts.EndsAt), facts.Reason, facts.ReviewReference);
        await store.EnterAsync(caller.AdminId, account, token);
        await store.LockAccountAsync(account, token);
        await store.LockTrialAsync(shop, token);
        if (await TrialExtensionAuthority.LockProviderAndAuthorizeAsync(
            store,
            clocks.Session,
            caller,
            true,
            token) is { } expired)
        {
            return expired;
        }

        if (await store.ReadAsync(account, command.OperationKey, token) is { } previous)
        {
            return previous.AdminId == caller.AdminId && previous.PayloadDigest == digest
                ? new TrialExtensionOutcome(previous.Result, Created: false) : Errors.TrialExtension.PayloadMismatch;
        }

        var version = await store.ReadVersionAsync(account, shop, token);
        if (version != command.CurrentVersion)
        {
            return Errors.TrialExtension.VersionConflict;
        }

        var preview = await TrialExtensionPreviews.ReadAsync(store, reader, clocks.Status, (account, shop, version), facts, token);
        if (preview.IsError)
        {
            return preview.Errors;
        }

        if (preview.Value.SourceHash != hash)
        {
            return Errors.TrialExtension.VersionConflict;
        }

        var result = Result(preview.Value, command.OperationKey);
        await store.SaveAsync(new(result, caller.AdminId, caller.SessionId, digest),
            ParseEnd(result.PreviousEndsAt), facts.EndsAt, token);
        if (await TrialExtensionAuthority.LockProviderAndAuthorizeAsync(
            store,
            clocks.Session,
            caller,
            true,
            token) is { } lost)
        {
            return lost;
        }

        return new TrialExtensionOutcome(result, Created: true);
    }

    private static DateTimeOffset ParseEnd(string value) => Grants.ComplimentaryGrantFacts.ParseInstant(value)!.Value;

    private static TrialExtensionResultV1 Result(TrialExtensionPreviewV1 preview, Guid key) =>
        new(preview.AccountId, preview.ShopId, preview.ShopName, preview.TermId, preview.StartsAt, preview.OriginalEndsAt,
            preview.CurrentEndsAt, preview.EndsAt, preview.Reason, preview.ReviewReference, preview.CurrentVersion,
            preview.CurrentVersion + 1, preview.SourceHash, preview.EvaluatedAt, preview.AccountTrialCap,
            preview.AccountTrialCapReached, key, Guid.NewGuid());
}
