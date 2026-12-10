using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Recovers administrator access without bypassing MFA. Both paths need the account password plus a
/// one-use proof (a recovery code, or a reviewed reset grant); both end every session and leave only an
/// enrollment credential, so business access returns solely through a newly verified authenticator.
/// </summary>
public sealed partial class AdminRecoveryHandler(IAdminRecoveryStore store, IBootstrapSecrets secrets,
    TimeProvider clock, AuditEvidenceFactory audit)
{
    public Task<ErrorOr<EnrollmentGrant>> RedeemCodeAsync(string? email, string? password, string? recoveryCode,
        string? continuationKey, CancellationToken cancellationToken)
    {
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        var code = AdminRecoveryRules.NormalizeCode(recoveryCode);
        var continuationDigest = AdminRecoveryProofs.ContinuationDigest(continuationKey);
        return store.InTransactionAsync<ErrorOr<EnrollmentGrant>>(async token =>
        {
            await store.LockOwnerFenceAsync(token);
            var admin = await store.LockByEmailAsync(normalizedEmail, token);
            var verified = AdminRecoveryProofs.PasswordMatches(secrets, password, admin?.PasswordHash);
            var now = clock.GetUtcNow();
            if (!verified || admin is not { DeactivatedAt: null } || code is null)
                return AdminRecoveryProofs.Refuse(store, audit, admin?.Id, now);

            var use = await store.ConsumeRecoveryCodeAsync(admin.Id, code, continuationDigest is not null, now, token);
            if (use == RecoveryCodeUse.Invalid) return AdminRecoveryProofs.Refuse(store, audit, admin.Id, now);
            if (use == RecoveryCodeUse.ContinuationRequired) return AdminRecoveryRules.ContinuationRequired;
            var before = AdminRecoveryProofs.Reference(admin);
            await store.ResetMfaAsync(admin, now, keepRecoveryCodes: true, token);
            if (use == RecoveryCodeUse.FinalCodeConsumed) admin.SaveRecoveryContinuation(continuationDigest!);
            store.Add(AdminRecovery.FromCode(admin.Id, now));
            store.Add(audit.Create(BootstrapAuditAction.RecoveryCodeRedeemed, now, AuditActor.Enrollment,
                AuditReason.RecoveryCodeAccepted, admin.Id, before: before,
                after: AdminRecoveryProofs.Reference(admin, now)));
            return AdminRecoveryProofs.IssueEnrollment(store, secrets, admin.Id, now);
        }, cancellationToken);
    }

    public Task<ErrorOr<EnrollmentGrant>> ContinueEnrollmentAsync(string? email, string? password, string? continuationKey,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        var digest = AdminRecoveryProofs.ContinuationDigest(continuationKey);
        return store.InTransactionAsync<ErrorOr<EnrollmentGrant>>(async token =>
        {
            var admin = await store.LockByEmailAsync(normalizedEmail, token);
            var verified = AdminRecoveryProofs.PasswordMatches(secrets, password, admin?.PasswordHash);
            var now = clock.GetUtcNow();
            if (!verified || admin is not { DeactivatedAt: null, MfaEnrolledAt: null, RecoveryContinuationDigest: { } saved }
                || digest is null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest), Convert.FromHexString(saved)))
                return AdminRecoveryProofs.Refuse(store, audit, admin?.Id, now);

            await store.RevokeEnrollmentAsync(admin.Id, now, token);
            store.Add(audit.Create(BootstrapAuditAction.EnrollmentResumed, now, AuditActor.Enrollment,
                AuditReason.EnrollmentResumed, admin.Id));
            return AdminRecoveryProofs.IssueEnrollment(store, secrets, admin.Id, now);
        }, cancellationToken);
    }

    public Task<ErrorOr<EnrollmentGrant>> RedeemResetAsync(string? email, string? password, string? resetToken,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        var digest = BootstrapValidation.IsRecoveryResetValid(resetToken) ? secrets.HashRecoveryReset(resetToken!) : null;
        return store.InTransactionAsync<ErrorOr<EnrollmentGrant>>(async token =>
        {
            var admin = await store.LockByEmailAsync(normalizedEmail, token);
            var verified = AdminRecoveryProofs.PasswordMatches(secrets, password, admin?.PasswordHash);
            var now = clock.GetUtcNow();
            var reset = admin is null || digest is null ? null : await store.LockResetAsync(admin.Id, digest, token);
            if (!verified || admin is not { DeactivatedAt: null, MfaEnrolledAt: null } || reset?.IsOpen(now) != true)
                return AdminRecoveryProofs.Refuse(store, audit, admin?.Id, now);

            reset.Redeem(now);
            await store.RevokeEnrollmentAsync(admin.Id, now, token);
            store.Add(audit.Create(BootstrapAuditAction.RecoveryResetRedeemed, now, AuditActor.Enrollment,
                AuditReason.RecoveryResetAccepted, admin.Id, before: AdminRecoveryProofs.Reference(admin),
                after: AdminRecoveryProofs.Reference(admin, now)));
            return AdminRecoveryProofs.IssueEnrollment(store, secrets, admin.Id, now);
        }, cancellationToken);
    }
}
