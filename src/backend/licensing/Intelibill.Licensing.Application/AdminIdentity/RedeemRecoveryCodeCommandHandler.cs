using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Recovers administrator access with the account password and one unused recovery code, without bypassing MFA: every
/// session ends and only a recovery enrollment credential is issued. The last code also needs a continuation key.
/// </summary>
public sealed class RedeemRecoveryCodeCommandHandler(IAdminRecoveryStore store, AdminCredentialSecrets secrets,
    ApplicationClock clock, AuditEvidenceFactory audit)
{
    public Task<ErrorOr<EnrollmentGrant>> Handle(RedeemRecoveryCodeCommand command, CancellationToken cancellationToken)
    {
        var (email, password, recoveryCode, continuationKey) = command;
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        var code = AdminRecoveryRules.NormalizeCode(recoveryCode);
        var continuationDigest = AdminRecoveryProofs.ContinuationDigest(continuationKey);
        return store.InTransactionAsync<ErrorOr<EnrollmentGrant>>(async token =>
        {
            await store.LockOwnerFenceAsync(token);
            var admin = await store.LockByEmailAsync(normalizedEmail, token);
            var verified = AdminPasswordCheck.PasswordMatches(secrets.Secrets, password, admin?.PasswordHash);
            var now = clock.Time.GetUtcNow();
            if (!verified || admin is not { DeactivatedAt: null } || code is null)
            {
                return AdminRecoveryProofs.Refuse(store, audit, admin?.Id, now);
            }

            var use = await store.ConsumeRecoveryCodeAsync(admin.Id, code, continuationDigest is not null, now, token);
            if (use == RecoveryCodeUse.Invalid)
            {
                return AdminRecoveryProofs.Refuse(store, audit, admin.Id, now);
            }

            if (use == RecoveryCodeUse.ContinuationRequired)
            {
                return Errors.Admin.RecoveryContinuationRequired;
            }

            var before = AdminRecoveryProofs.Reference(admin);
            await store.ResetMfaAsync(admin, now, keepRecoveryCodes: true, token);
            if (use == RecoveryCodeUse.FinalCodeConsumed)
            {
                admin.SaveRecoveryContinuation(continuationDigest!);
            }

            store.Add(AdminRecovery.FromCode(admin.Id, now));
            store.Add(audit.Create(BootstrapAuditAction.RecoveryCodeRedeemed, now, AuditActor.Enrollment,
                AuditReason.RecoveryCodeAccepted, admin.Id, before: before,
                after: AdminRecoveryProofs.Reference(admin, now)));
            return AdminRecoveryProofs.IssueEnrollment(store, secrets.Secrets, admin.Id, now);
        }, cancellationToken);
    }
}
