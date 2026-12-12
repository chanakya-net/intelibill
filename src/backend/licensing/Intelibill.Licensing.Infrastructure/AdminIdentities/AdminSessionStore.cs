using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Audit;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities.Mfa;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.AdminIdentities;

internal sealed partial class AdminSessionStore(LicensingDbContext context, AdminMfaStore mfa, AdminMfaKeys keys,
    AdminRefreshCredentialService refresh, TimeProvider clock, AuditEvidenceFactory audit)
    : IAdminSessionStore
{
    public async Task<ErrorOr<AdminSessionGrant>> OpenAsync(string? normalizedEmail, Func<string?, bool> passwordMatches,
        string? otp, CancellationToken cancellationToken)
    {
        // Only the password check is speculative. Release the read connection before BCrypt.
        var identities = context.Set<AdminIdentity>()
            .Where(row => row.Email == normalizedEmail);
        var checkedHash = await identities
            .AsNoTracking()
            .Select(row => row.PasswordHash)
            .SingleOrDefaultAsync(cancellationToken);
        var matches = passwordMatches(checkedHash);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Brief, cancellationToken);
        var rows = await identities.ForUpdate().ToListAsync(cancellationToken);
        var admin = rows.SingleOrDefault();
        if (!string.Equals(checkedHash, admin?.PasswordHash, StringComparison.Ordinal))
        {
            matches = passwordMatches(admin?.PasswordHash);
        }

        var now = clock.GetUtcNow();
        var result = await TryOpenAsync(admin, matches, otp, now, cancellationToken);
        context.Add(result.IsError
            ? audit.Create(BootstrapAuditAction.SignInRefused, now, AuditActor.Unauthenticated,
                AuditReason.CredentialsRefused, admin?.Id)
            : audit.Create(BootstrapAuditAction.SignInSucceeded, now, AuditActor.Administrator,
                AuditReason.CredentialsVerified, admin!.Id));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<ErrorOr<AdminSessionGrant>> TryOpenAsync(AdminIdentity? admin, bool matches, string? otp,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!matches || admin?.MfaEnrolledAt is null || admin.DeactivatedAt is not null)
        {
            return Errors.Admin.InvalidSignIn;
        }

        var totp = await mfa.ReadTotpAsync(admin.Id, cancellationToken);
        if (totp?.LastAcceptedStep is null)
        {
            return Errors.Admin.InvalidSignIn;
        }

        if (AdminMfaVerifier.CheckBudget(totp, now) is { } limited)
        {
            return limited;
        }

        var proof = AdminMfaVerifier.ConsumeStep(keys, totp, otp, now);
        if (proof.IsError)
        {
            return proof.FirstError.Type == ErrorType.Failure ? proof.FirstError : Errors.Admin.InvalidSignIn;
        }

        var session = new AdminSession(Guid.NewGuid(), admin.Id, now);
        context.Add(session);
        return new AdminSessionGrant(session, refresh.IssueRoot(session), now);
    }

    public async Task<AdminSessionAccess?> AuthorizeAsync(Guid adminId, Guid sessionId, DateTimeOffset accessExpiresAt,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (now >= accessExpiresAt)
        {
            return null;
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var active = await context.Database.SqlQuery<LiveAccess>($"""
            UPDATE public.admin_sessions AS session
            SET last_seen_at = GREATEST(session.last_seen_at, {now})
            FROM public.admin_identities AS admin
            WHERE session.id = {sessionId} AND session.admin_id = {adminId}
              AND admin.id = session.admin_id AND admin.deactivated_at IS NULL AND admin.mfa_enrolled_at IS NOT NULL
              AND session.revoked_at IS NULL AND session.mfa_verified_at <= {now}
              AND session.created_at > {now - AdminSession.AbsoluteLifetime}
              AND session.last_seen_at > {now - AdminSession.IdleLifetime}
              AND session.last_seen_at < {now}
            RETURNING session.mfa_verified_at, admin.capabilities AS capability_mask
            """).ToListAsync(cancellationToken);
        var access = active.SingleOrDefault() ?? await ReadUnchangedAccessAsync(adminId, sessionId, now, cancellationToken);
        return access is null ? null : new AdminSessionAccess(adminId, access.MfaVerifiedAt,
            AdminCapabilityNames.ToClaims((AdminCapability)access.CapabilityMask));
    }

    private async Task<LiveAccess?> ReadUnchangedAccessAsync(Guid adminId, Guid sessionId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // A new statement can see a concurrent request's completed touch. The shared lock still fences revocation.
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var active = await context.Database.SqlQuery<LiveAccess>($"""
            SELECT session.mfa_verified_at, admin.capabilities AS capability_mask
            FROM public.admin_sessions AS session
            JOIN public.admin_identities AS admin ON admin.id = session.admin_id
            WHERE session.id = {sessionId} AND session.admin_id = {adminId}
              AND admin.deactivated_at IS NULL AND admin.mfa_enrolled_at IS NOT NULL
              AND session.revoked_at IS NULL AND session.mfa_verified_at <= {now}
              AND session.created_at > {now - AdminSession.AbsoluteLifetime}
              AND session.last_seen_at >= {now}
            FOR SHARE OF session
            """).ToListAsync(cancellationToken);
        return active.SingleOrDefault();
    }

    private sealed record LiveAccess(DateTimeOffset MfaVerifiedAt, int CapabilityMask);
}
