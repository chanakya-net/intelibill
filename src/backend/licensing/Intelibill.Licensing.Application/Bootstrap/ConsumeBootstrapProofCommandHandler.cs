using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>
/// Consumes the prepared setup proof once, from the prepared origin, creating the first platform owner with only an
/// MFA-pending enrollment credential.
/// </summary>
public sealed class ConsumeBootstrapProofCommandHandler(IBootstrapStore store, AdminCredentialSecrets secrets,
    ApplicationClock clock, AuditEvidenceFactory audit)
{
    public Task<ErrorOr<EnrollmentGrant>> Handle(ConsumeBootstrapProofCommand command, CancellationToken cancellationToken)
    {
        var (proofToken, password, origin) = command;
        return store.WithLockedBootstrapAsync<ErrorOr<EnrollmentGrant>>((state, _) =>
            Task.FromResult(Consume(state, proofToken, password, origin)), cancellationToken);
    }

    private ErrorOr<EnrollmentGrant> Consume(
        InitialAdminBootstrap state, string? proofToken, string? password, string origin)
    {
        var now = clock.Time.GetUtcNow();
        if (!state.IsAvailable(now) || !string.Equals(state.AdminOrigin, origin, StringComparison.Ordinal))
        {
            return Errors.Bootstrap.Unavailable;
        }

        if (!BootstrapValidation.IsProofValid(proofToken) || !BootstrapValidation.IsPasswordValid(password)
            || !secrets.Secrets.MatchesProof(proofToken!, state.ProofDigest!))
        {
            store.Add(audit.Create(BootstrapAuditAction.ProofRefused, now, AuditActor.Unauthenticated,
                AuditReason.SetupProofInvalid));
            return Errors.Bootstrap.InvalidSetup;
        }

        var passwordHash = secrets.Secrets.HashPassword(password!);
        // Work under the row lock and enforce expiry through consumption.
        now = clock.Time.GetUtcNow();
        if (!state.IsAvailable(now))
        {
            return Errors.Bootstrap.Unavailable;
        }

        var id = Guid.NewGuid();
        store.Add(new AdminIdentity(id, state.VerifiedEmail!, passwordHash, state.VerificationReference!, now,
            AdminCapability.PlatformOwner));
        state.Consume(id, now);
        store.Add(audit.Create(BootstrapAuditAction.OwnerCreated, now, AuditActor.Unauthenticated,
            AuditReason.BootstrapConsumed, id,
            before: new(AuditTarget.Bootstrap, null, AuditState.Prepared, MilestoneAt: state.PreparedAt),
            after: new(AuditTarget.Bootstrap, null, AuditState.Consumed, MilestoneAt: now)));
        return BootstrapEnrollments.Issue(store, secrets.Secrets, id, now);
    }
}

public sealed record EnrollmentGrant(BootstrapSecret Credential, DateTimeOffset ExpiresAt);
