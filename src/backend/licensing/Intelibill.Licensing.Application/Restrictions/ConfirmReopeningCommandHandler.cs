using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Reopens a closed shop for a Licensing Manager with recent MFA, from a preview whose version and impact digest still
/// hold under the account lock, once the owner's recorded consent is confirmed with the merchant. Authority is re-read
/// after the lock and again before commit.
/// </summary>
public sealed class ConfirmReopeningCommandHandler(IClosureStore closures, ISuspensionStore suspensions,
    ISubscriptionAccessFactsReader terms, ISubscriptionStatusStore scope, SubscriptionStatusClocks clocks,
    IMerchantClosureValidation merchant)
{
    public Task<ErrorOr<ReopeningOutcome>> Handle(ConfirmReopeningCommand message, CancellationToken ct)
    {
        var (caller, account, closure, shop, command) = message;
        return scope.InProviderTransactionAsync<ReopeningOutcome>(async token =>
        {
            var authority = await ReopeningAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, true, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            await scope.UseAccountAsync(account, token);
            await closures.LockAccountAsync(account, token);
            authority = await ReopeningAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, true, token);
            if (authority.IsError)
            {
                return authority.Errors;
            }

            return command is not { } valid || !valid.IsValid() ? Errors.Reopening.Invalid
                : await SaveAsync(caller, (account, closure, shop), valid, authority.Value, token);
        }, ct);
    }

    private async Task<ErrorOr<ReopeningOutcome>> SaveAsync(
        AdminSessionCaller caller,
        (Guid Account, Guid Closure, Guid Shop) identity,
        ReviewReopeningCommand command,
        DateTimeOffset mfaAt,
        CancellationToken ct)
    {
        var (account, closure, shop) = identity;
        // The member names account, closure, shop and command are part of the payload digest.
        var digest = RestrictionDigests.Hash(new { action = "ReopenShop", account, closure, shop, command });
        if (await closures.ReadReopeningOperationAsync(account, command.OperationKey, ct) is { } prior)
        {
            return prior.ReopenedBy == caller.AdminId && prior.PayloadDigest == digest
                ? new ReopeningOutcome(prior.Decision, false) : Errors.Reopening.PayloadMismatch;
        }

        var target = await closures.ReadReopeningTargetAsync(account, closure, shop, ct);
        if (target is null)
        {
            return Errors.Reopening.NotFound;
        }

        if (target.Reopened)
        {
            return Errors.Reopening.AlreadyReopened;
        }

        var impact = await ReopeningImpacts.ReadAsync(scope, terms, suspensions, clocks.Status, (account, target), ct);
        if (impact.Version != command.ExpectedVersion || impact.ImpactDigest != command.ImpactDigest)
        {
            return Errors.Reopening.VersionConflict;
        }

        if (!impact.CoverageAdequate || impact.Coverage is not { } coverage)
        {
            return Errors.Reopening.CoverageRequired;
        }

        var recordedAt = EntitlementSnapshotsV1.Instant(clocks.Session);
        var consent = await closures.ResolveConsentAsync(account, closure, shop, command.OwnerConsentReference!, ct);
        if (consent is null || command.OwnerConsentUserId != Guid.Empty && command.OwnerConsentUserId != consent.ActorId ||
            command.OwnerConsentAt != default && command.OwnerConsentAt != consent.ConsentedAt)
        {
            return Errors.Reopening.ConsentRequired;
        }

        command = command with { OwnerConsentUserId = consent.ActorId, OwnerConsentAt = consent.ConsentedAt };
        if (command.OwnerConsentAt <= target.ClosedAt || command.OwnerConsentAt > recordedAt ||
            await closures.UsedReopeningConsentAsync(account, shop, command.OwnerConsentReference!.Trim(), ct))
        {
            return Errors.Reopening.ConsentRequired;
        }

        var owner = await CheckOwnerAsync(account, target, consent, ct);
        if (owner.IsError)
        {
            return owner.Errors;
        }

        if (coverage.PaidThrough <= EntitlementSnapshotsV1.Instant(clocks.Status))
        {
            return Errors.Reopening.CoverageRequired;
        }

        var decision = new ReopeningDecision(Guid.NewGuid(), closure, shop, target.Version + 1, recordedAt);
        await closures.SaveReopeningAsync(new(decision, account, target.AffiliationRequestId, caller.AdminId,
            caller.SessionId, mfaAt, impact.EvaluatedAt, digest, command, coverage), ct);
        var authority = await ReopeningAuthority.LockProviderAndAuthorizeAsync(scope, clocks.Session, caller, true, ct);
        return authority.IsError ? authority.Errors : new ReopeningOutcome(decision, true);
    }

    private async Task<ErrorOr<Success>> CheckOwnerAsync(Guid account, ReopeningTarget target, StoredOwnerConsent consent,
        CancellationToken ct)
    {
        var deadline = clocks.Session.GetUtcNow().AddSeconds(8);
        ClosureTargetV1[] targets = [new(target.ShopId, target.AffiliationRequestId, target.Version, target.ShopName)];
        var owner = new ReopeningAuthorityV1(consent.MembershipId, consent.OwnerVersion);
        var request = new ClosureValidationV1(account, target.ClosureId, Guid.NewGuid(), deadline, ShopClosureDigests.Digest(targets),
            targets, consent.ActorId, false)
        { ReopeningOwner = owner };
        var reply = await merchant.CheckAsync(request, ct);
        if (reply.IsError)
        {
            return reply.FirstError.Code == ShopClosuresV1.ReviewChangedCode ? Errors.Reopening.ConsentRequired : reply.Errors;
        }

        return clocks.Session.GetUtcNow() < deadline && reply.Value.Targets is [var verified] &&
            verified.ConsentId == consent.MembershipId && verified.WorkDigest == ShopClosureDigests.Digest(owner)
                ? Result.Success : Errors.Reopening.ConsentRequired;
    }
}
