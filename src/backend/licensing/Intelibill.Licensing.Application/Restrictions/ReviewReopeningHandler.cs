using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed class ReviewReopeningHandler(IClosureStore closures, ISuspensionStore suspensions,
    ISubscriptionAccessFactsReader terms, ISubscriptionStatusStore scope, TimeProvider lifecycleClock, TimeProvider sessionClock,
    IMerchantClosureValidation merchant)
{
    public Task<ErrorOr<ReopeningImpact>> PreviewAsync(AdminSessionCaller caller, Guid account, Guid closure, Guid shop,
        CancellationToken ct) => InScopeAsync<ReopeningImpact>(caller, account, false, async (_, token) =>
    {
        var target = await closures.ReadReopeningTargetAsync(account, closure, shop, token);
        if (target is null) return ReopeningErrors.Missing;
        if (target.Reopened) return ReopeningErrors.Reopened;
        var impact = await ReopeningImpacts.ReadAsync(scope, terms, suspensions, lifecycleClock, account, target, token);
        return impact with { OwnerConsents = await closures.ListOwnerConsentsAsync(account, closure, shop, token) };
    }, ct);

    public Task<ErrorOr<ReopeningOutcome>> ReviewAsync(AdminSessionCaller caller, Guid account, Guid closure, Guid shop,
        ReviewReopeningCommand? command, CancellationToken ct) =>
        InScopeAsync<ReopeningOutcome>(caller, account, true, async (mfaAt, token) =>
            command is not { } valid || !valid.IsValid() ? ReopeningErrors.Invalid
                : await SaveAsync(caller, account, closure, shop, valid, mfaAt, token), ct);

    private async Task<ErrorOr<ReopeningOutcome>> SaveAsync(AdminSessionCaller caller, Guid account, Guid closure, Guid shop,
        ReviewReopeningCommand command, DateTimeOffset mfaAt, CancellationToken ct)
    {
        var digest = RestrictionDigests.Hash(new { action = "ReopenShop", account, closure, shop, command });
        if (await closures.ReadReopeningOperationAsync(account, command.OperationKey, ct) is { } prior)
            return prior.ReopenedBy == caller.AdminId && prior.PayloadDigest == digest
                ? new ReopeningOutcome(prior.Decision, false) : ReopeningErrors.PayloadMismatch;

        var target = await closures.ReadReopeningTargetAsync(account, closure, shop, ct);
        if (target is null) return ReopeningErrors.Missing;
        if (target.Reopened) return ReopeningErrors.Reopened;
        var impact = await ReopeningImpacts.ReadAsync(scope, terms, suspensions, lifecycleClock, account, target, ct);
        if (impact.Version != command.ExpectedVersion || impact.ImpactDigest != command.ImpactDigest)
            return ReopeningErrors.Conflict;
        if (!impact.CoverageAdequate || impact.Coverage is not { } coverage) return ReopeningErrors.Coverage;
        var recordedAt = EntitlementSnapshotsV1.Instant(sessionClock);
        var consent = await closures.ResolveConsentAsync(account, closure, shop, command.OwnerConsentReference!, ct);
        if (consent is null || command.OwnerConsentUserId != Guid.Empty && command.OwnerConsentUserId != consent.ActorId ||
            command.OwnerConsentAt != default && command.OwnerConsentAt != consent.ConsentedAt)
            return ReopeningErrors.Consent;
        command = command with { OwnerConsentUserId = consent.ActorId, OwnerConsentAt = consent.ConsentedAt };
        if (command.OwnerConsentAt <= target.ClosedAt || command.OwnerConsentAt > recordedAt ||
            await closures.UsedReopeningConsentAsync(account, shop, command.OwnerConsentReference!.Trim(), ct))
            return ReopeningErrors.Consent;
        var owner = await CheckOwnerAsync(account, target, consent, ct);
        if (owner.IsError) return owner.Errors;
        if (coverage.PaidThrough <= EntitlementSnapshotsV1.Instant(lifecycleClock))
            return ReopeningErrors.Coverage;

        var decision = new ReopeningDecision(Guid.NewGuid(), closure, shop, target.Version + 1, recordedAt);
        await closures.SaveReopeningAsync(new(decision, account, target.AffiliationRequestId, caller.AdminId,
            caller.SessionId, mfaAt, impact.EvaluatedAt, digest, command, coverage), ct);
        var authority = await ReopeningAuthority.AuthorizeAsync(scope, sessionClock, caller, true, ct);
        return authority.IsError ? authority.Errors : new ReopeningOutcome(decision, true);
    }

    private async Task<ErrorOr<Success>> CheckOwnerAsync(Guid account, ReopeningTarget target, StoredOwnerConsent consent,
        CancellationToken ct)
    {
        var deadline = sessionClock.GetUtcNow().AddSeconds(8);
        ClosureTargetV1[] targets = [new(target.ShopId, target.AffiliationRequestId, target.Version, target.ShopName)];
        var owner = new ReopeningAuthorityV1(consent.MembershipId, consent.OwnerVersion);
        var request = new ClosureValidationV1(account, target.ClosureId, Guid.NewGuid(), deadline, CloseShopHandler.Digest(targets),
            targets, consent.ActorId, false) { ReopeningOwner = owner };
        var reply = await merchant.CheckAsync(request, ct);
        if (reply.IsError) return reply.FirstError.Code == ShopClosuresV1.ReviewChangedCode ? ReopeningErrors.Consent : reply.Errors;
        return sessionClock.GetUtcNow() < deadline && reply.Value.Targets is [var verified] &&
            verified.ConsentId == consent.MembershipId && verified.WorkDigest == CloseShopHandler.Digest(owner)
                ? Result.Success : ReopeningErrors.Consent;
    }

    private Task<ErrorOr<T>> InScopeAsync<T>(AdminSessionCaller caller, Guid account, bool write,
        Func<DateTimeOffset, CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct) =>
        scope.InProviderTransactionAsync<T>(async token =>
        {
            var authority = await ReopeningAuthority.AuthorizeAsync(scope, sessionClock, caller, write, token);
            if (authority.IsError) return authority.Errors;
            await scope.UseAccountAsync(account, token);
            await closures.LockAccountAsync(account, token);
            authority = await ReopeningAuthority.AuthorizeAsync(scope, sessionClock, caller, write, token);
            return authority.IsError ? authority.Errors : await operation(authority.Value, token);
        }, ct);
}
