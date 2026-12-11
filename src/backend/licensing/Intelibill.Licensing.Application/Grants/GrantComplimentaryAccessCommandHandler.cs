using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>
/// Provider confirmation of dated complimentary access. Only a live, MFA-enrolled administrator holding the persisted
/// Licensing Manager grant on a live session with recent MFA qualifies. Authority is re-read under lock before any
/// receipt is disclosed, after the account fence wait and again before commit. A committed replay precedes every
/// current-time or version check. The named shops' coverage locks follow the account fence, and
/// <see cref="ComplimentaryGrantShopPolicy"/> judges the shops under them.
/// </summary>
public sealed class GrantComplimentaryAccessCommandHandler(IComplimentaryGrantStore store,
    ISubscriptionAccessFactsReader reader, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<ComplimentaryGrantOutcome>> Handle(GrantComplimentaryAccessCommand command, CancellationToken ct)
    {
        var (caller, account, request) = command;
        return store.InTransactionAsync<ComplimentaryGrantOutcome>(token => GrantAsync(caller, account, request, token), ct);
    }

    private async Task<ErrorOr<ComplimentaryGrantOutcome>> GrantAsync(AdminSessionCaller caller, Guid account,
        ConfirmComplimentaryGrantV1? request, CancellationToken token)
    {
        if (await ComplimentaryGrantAuthority.LockProviderAndAuthorizeAsync(
            store,
            clocks.Session,
            caller,
            recentMfa: true,
            token) is { } denied)
        {
            return denied;
        }

        var facts = Validate(account, request);
        if (facts is null)
        {
            return Errors.Grant.Invalid;
        }

        var digest = ComplimentaryGrantSource.Digest(account, request!.OperationKey, facts, request.ExpectedVersion, request.SourceHash!);

        await store.EnterAsync(caller.AdminId, account, token);
        await store.LockAccountAsync(account, token);
        await store.LockShopsAsync(facts.ShopIds, token);
        if (await ComplimentaryGrantAuthority.LockProviderAndAuthorizeAsync(
            store,
            clocks.Session,
            caller,
            recentMfa: true,
            token) is { } expired)
        {
            return expired;
        }

        if (await store.ReadAsync(account, request.OperationKey, token) is { } previous)
        {
            return previous.AdminId == caller.AdminId && previous.PayloadDigest == digest
                ? new ComplimentaryGrantOutcome(ComplimentaryGrantSource.Result(previous), Created: false)
                : Errors.Grant.PayloadMismatch;
        }

        // A preview made before any later grant is stale, whatever else changed since.
        if (await store.ReadRevisionAsync(account, token) != request.ExpectedVersion)
        {
            return Errors.Grant.VersionConflict;
        }

        var source = await ComplimentaryGrantSource.ReadAsync(store, reader, account, facts, Instant(), token);
        if (source.IsError)
        {
            return source.Errors;
        }

        if (source.Value.Revision != request.ExpectedVersion || source.Value.Hash != request.SourceHash)
        {
            return Errors.Grant.VersionConflict;
        }

        var coverage = await store.ReadShopCoverageAsync(account, source.Value.Shops, facts.StartsAt, facts.EndsAt, null, token);
        if (ComplimentaryGrantShopPolicy.Check(coverage, facts.ShopIds.Length) is { } refused)
        {
            return refused;
        }

        var grant = new StoredComplimentaryGrant(Guid.NewGuid(), Guid.NewGuid(), account, request.OperationKey, caller.AdminId,
            caller.SessionId, facts, request.ExpectedVersion, request.SourceHash!, digest, source.Value.At, source.Value.Shops,
            source.Value.PaidTermId);
        await store.SaveAsync(grant, token);
        if (await ComplimentaryGrantAuthority.LockProviderAndAuthorizeAsync(
            store,
            clocks.Session,
            caller,
            recentMfa: true,
            token) is { } lost)
        {
            return lost;
        }

        return new ComplimentaryGrantOutcome(ComplimentaryGrantSource.Result(grant), Created: true);
    }

    private static ComplimentaryGrantFacts? Validate(Guid account, ConfirmComplimentaryGrantV1? request) =>
        request is { Confirmed: true, ExpectedVersion: >= 0 } && account != Guid.Empty && request.OperationKey != Guid.Empty
        && ComplimentaryGrantSource.ValidHash(request.SourceHash)
            ? ComplimentaryGrantFacts.From(request.ShopIds, request.StartsAt, request.EndsAt, request.MemberAllowance,
                request.Reason, request.PaymentOrderId)
            : null;

    private DateTimeOffset Instant() => SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
}
