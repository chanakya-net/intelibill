using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Issues a fresh recovery enrollment credential to an administrator who redeemed the last recovery code and has not yet
/// enrolled an authenticator, on the account password and the continuation key saved with that code.
/// </summary>
public sealed class ContinueRecoveryEnrollmentCommandHandler(IAdminRecoveryStore store, AdminCredentialSecrets secrets,
    ApplicationClock clock, AuditEvidenceFactory audit)
{
    public Task<ErrorOr<EnrollmentGrant>> Handle(ContinueRecoveryEnrollmentCommand command,
        CancellationToken cancellationToken)
    {
        var (email, password, continuationKey) = command;
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        var digest = AdminRecoveryProofs.ContinuationDigest(continuationKey);
        return store.InTransactionAsync<ErrorOr<EnrollmentGrant>>(async token =>
        {
            var admin = await store.LockByEmailAsync(normalizedEmail, token);
            var verified = AdminPasswordCheck.PasswordMatches(secrets.Secrets, password, admin?.PasswordHash);
            var now = clock.Time.GetUtcNow();
            if (!verified || admin is not { DeactivatedAt: null, MfaEnrolledAt: null, RecoveryContinuationDigest: { } saved }
                || digest is null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest), Convert.FromHexString(saved)))
            {
                return AdminRecoveryProofs.Refuse(store, audit, admin?.Id, now);
            }

            await store.RevokeEnrollmentAsync(admin.Id, now, token);
            store.Add(audit.Create(BootstrapAuditAction.EnrollmentResumed, now, AuditActor.Enrollment,
                AuditReason.EnrollmentResumed, admin.Id));
            return AdminRecoveryProofs.IssueEnrollment(store, secrets.Secrets, admin.Id, now);
        }, cancellationToken);
    }
}
