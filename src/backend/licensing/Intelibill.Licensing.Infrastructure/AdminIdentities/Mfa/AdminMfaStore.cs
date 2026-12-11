using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Common.Errors;
using ErrorOr;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.AdminIdentities.Mfa;

internal sealed class AdminMfaStore(LicensingDbContext context, AuditEvidenceFactory audit)
{
    internal async Task<ErrorOr<T>> WithAdminAsync<T>(Guid adminId,
        Func<AdminIdentity, Task<ErrorOr<T>>> operation, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Brief, cancellationToken);
        var admin = await LockAdminAsync(context, adminId, cancellationToken);
        if (admin is null) return Errors.Mfa.Unavailable;

        var result = await operation(admin);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    // Verification never mutates admin_identities: FOR SHARE serializes against deactivation and recovery
    // (which take FOR UPDATE) while letting concurrent business operations by the same admin coexist.
    internal async Task<ErrorOr<T>> WithAdminShareAsync<T>(
        Guid adminId,
        Func<AdminIdentity, Task<ErrorOr<T>>> operation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Brief, cancellationToken);
        var rows = await context.Set<AdminIdentity>()
            .FromSql($"SELECT *, xmin FROM public.admin_identities WHERE id = {adminId} FOR SHARE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var admin = rows.SingleOrDefault();
        if (admin is null)
            return Errors.Mfa.Unavailable;

        var result = await operation(admin);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    // Resume and every MFA mutation serialize on this row before touching credentials.
    internal static async Task<AdminIdentity?> LockAdminAsync(
        LicensingDbContext context, Guid adminId, CancellationToken cancellationToken)
    {
        // A caller can verify more than once per scope. Discard any snapshot loaded by
        // the preceding transaction before reading under the new lock.
        var tracked = context.Set<AdminIdentity>().Local.FindEntry(adminId);
        if (tracked is not null) tracked.State = EntityState.Detached;
        var rows = await context.Set<AdminIdentity>()
            .FromSql($"SELECT *, xmin FROM public.admin_identities WHERE id = {adminId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    internal async Task<AdminTotp?> LockTotpAsync(Guid adminId, CancellationToken cancellationToken)
    {
        var tracked = context.Set<AdminTotp>().Local.FindEntry(adminId);
        if (tracked is not null)
            tracked.State = EntityState.Detached;
        var rows = await context.Set<AdminTotp>()
            .FromSql($"SELECT * FROM public.admin_totp WHERE admin_id = {adminId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    internal Task<AdminTotp?> ReadTotpAsync(Guid adminId, CancellationToken cancellationToken)
    {
        var tracked = context.Set<AdminTotp>().Local.FindEntry(adminId);
        if (tracked is not null) tracked.State = EntityState.Detached;
        return context.Set<AdminTotp>().SingleOrDefaultAsync(totp => totp.AdminId == adminId, cancellationToken);
    }

    internal Task<AdminRecoveryCode?> ReadRecoveryAsync(Guid adminId, string digest, CancellationToken cancellationToken) =>
        context.Set<AdminRecoveryCode>().SingleOrDefaultAsync(
            code => code.AdminId == adminId && code.Digest == digest && code.ConsumedAt == null, cancellationToken);

    /// <summary>Unused codes of an earlier enrollment stop working; consumed ones keep their instant.</summary>
    internal Task VoidRecoveryCodesAsync(Guid adminId, DateTimeOffset now, CancellationToken cancellationToken) =>
        context.Set<AdminRecoveryCode>().Where(code => code.AdminId == adminId && code.ConsumedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(code => code.ConsumedAt, now), cancellationToken);

    internal void Add(AdminTotp totp) => context.Add(totp);
    internal void Add(AdminRecoveryCode code) => context.Add(code);
    internal void Audit(Guid adminId, BootstrapAuditAction action, AuditReason reason, DateTimeOffset now,
        AuditReference? before = null, AuditReference? after = null) =>
        context.Add(audit.Create(action, now, AuditActor.Enrollment, reason, adminId, before: before, after: after));
}
