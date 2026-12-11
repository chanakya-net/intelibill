using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>
/// Issues the pending first owner a fresh enrollment credential, from the prepared origin, on the owner's email and
/// password; the previous credential is revoked.
/// </summary>
public sealed class ResumeBootstrapEnrollmentCommandHandler(IBootstrapStore store, AdminCredentialSecrets secrets,
    ApplicationClock clock, AuditEvidenceFactory audit)
{
    public Task<ErrorOr<EnrollmentGrant>> Handle(ResumeBootstrapEnrollmentCommand command,
        CancellationToken cancellationToken)
    {
        var (email, password, origin) = command;
        return store.WithLockedBootstrapAsync<ErrorOr<EnrollmentGrant>>(async (state, token) =>
        {
            var normalized = BootstrapValidation.NormalizeEmail(email);
            if (state.OwnerId is not { } ownerId || !string.Equals(state.AdminOrigin, origin, StringComparison.Ordinal))
            {
                return Errors.Bootstrap.ResumeRefused;
            }

            var owner = await store.LockPendingOwnerAsync(ownerId, token);
            if (owner is null)
            {
                return Errors.Bootstrap.ResumeRefused;
            }

            // Verify against the same stored hash for every well-formed password so email
            // mismatches do not expose the enrolled address through a cheap path.
            var verified = BootstrapValidation.IsPasswordValid(password) && secrets.Secrets.VerifyPassword(password!, owner.PasswordHash);
            var now = clock.Time.GetUtcNow();
            if (!verified || !string.Equals(owner.Email, normalized, StringComparison.Ordinal))
            {
                store.Add(audit.Create(BootstrapAuditAction.ResumeRefused, now, AuditActor.Unauthenticated,
                    AuditReason.EnrollmentProofInvalid, ownerId));
                return Errors.Bootstrap.ResumeRefused;
            }

            await store.RevokeEnrollmentAsync(ownerId, now, token);
            store.Add(audit.Create(BootstrapAuditAction.EnrollmentResumed, now, AuditActor.Enrollment,
                AuditReason.EnrollmentResumed, ownerId));
            return BootstrapEnrollments.Issue(store, secrets.Secrets, ownerId, now);
        }, cancellationToken);
    }
}
