using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// The steps every recovery path shares: the audited refusal, the recovery-only enrollment credential and the MFA-state
/// audit evidence. The constant-cost password check is <see cref="AdminPasswordCheck"/>.
/// </summary>
internal static class AdminRecoveryProofs
{
    private static readonly TimeSpan EnrollmentLifetime = TimeSpan.FromMinutes(15);

    internal static string? ContinuationDigest(string? key) =>
        key is { Length: 64 } && key.All(char.IsAsciiHexDigit)
            ? Convert.ToHexString(SHA256.HashData(Convert.FromHexString(key))) : null;

    internal static Error Refuse(IAdminRecoveryStore store, AuditEvidenceFactory audit, Guid? adminId, DateTimeOffset now)
    {
        store.Add(audit.Create(BootstrapAuditAction.RecoveryRefused, now, AuditActor.Unauthenticated,
            AuditReason.RecoveryProofInvalid, adminId));
        return Errors.Admin.RecoveryRefused;
    }

    internal static EnrollmentGrant IssueEnrollment(IAdminRecoveryStore store, IBootstrapSecrets secrets, Guid adminId,
        DateTimeOffset now)
    {
        var credential = secrets.CreateEnrollment();
        var expiry = now + EnrollmentLifetime;
        store.Add(new BootstrapEnrollmentCredential(Guid.NewGuid(), adminId, credential.Digest, now, expiry).ForRecovery());
        return new EnrollmentGrant(credential, expiry);
    }

    /// <summary>The administrator's MFA state as audit evidence; never an address or credential.</summary>
    internal static AuditReference Reference(AdminIdentity admin, DateTimeOffset? resetAt = null) =>
        resetAt is not null || admin.MfaEnrolledAt is null
            ? new(AuditTarget.Administrator, admin.Id, AuditState.MfaPending, MilestoneAt: resetAt ?? admin.VerifiedAt)
            : new(AuditTarget.Administrator, admin.Id, AuditState.MfaEnrolled, MilestoneAt: admin.MfaEnrolledAt);
}
