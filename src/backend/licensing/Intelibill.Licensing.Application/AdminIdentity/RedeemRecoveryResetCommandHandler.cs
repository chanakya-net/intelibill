using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Redeems a reviewed reset grant once, with the target's own password: every session ends and only a recovery
/// enrollment credential is issued, so business access returns solely through a newly verified authenticator.
/// </summary>
public sealed class RedeemRecoveryResetCommandHandler(IAdminRecoveryStore store, AdminCredentialSecrets secrets,
    ApplicationClock clock, AuditEvidenceFactory audit)
{
    public Task<ErrorOr<EnrollmentGrant>> Handle(RedeemRecoveryResetCommand command, CancellationToken cancellationToken)
    {
        var (email, password, resetToken) = command;
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        var digest = BootstrapValidation.IsRecoveryResetValid(resetToken) ? secrets.Secrets.HashRecoveryReset(resetToken!) : null;
        return store.InTransactionAsync<ErrorOr<EnrollmentGrant>>(async token =>
        {
            var admin = await store.LockByEmailAsync(normalizedEmail, token);
            var verified = AdminPasswordCheck.PasswordMatches(secrets.Secrets, password, admin?.PasswordHash);
            var now = clock.Time.GetUtcNow();
            var reset = admin is null || digest is null ? null : await store.LockResetAsync(admin.Id, digest, token);
            if (!verified || admin is not { DeactivatedAt: null, MfaEnrolledAt: null } || reset?.IsOpen(now) != true)
            {
                return AdminRecoveryProofs.Refuse(store, audit, admin?.Id, now);
            }

            reset.Redeem(now);
            await store.RevokeEnrollmentAsync(admin.Id, now, token);
            store.Add(audit.Create(BootstrapAuditAction.RecoveryResetRedeemed, now, AuditActor.Enrollment,
                AuditReason.RecoveryResetAccepted, admin.Id, before: AdminRecoveryProofs.Reference(admin),
                after: AdminRecoveryProofs.Reference(admin, now)));
            return AdminRecoveryProofs.IssueEnrollment(store, secrets.Secrets, admin.Id, now);
        }, cancellationToken);
    }
}
