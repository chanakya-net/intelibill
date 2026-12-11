using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// A live Platform Owner changes an administrator's capabilities, or disables them, under the owner fence and the
/// identity → session lock order; every refusal and change is audited and the target's sessions are revoked.
/// </summary>
public sealed class UpdateAdminCapabilitiesCommandHandler(IAdminCapabilitiesStore store, ApplicationClock clock,
    AuditEvidenceFactory audit)
{
    public Task<ErrorOr<AdminCapabilitiesRow>> Handle(UpdateAdminCapabilitiesCommand command, CancellationToken token)
    {
        var (caller, targetId, request) = command;
        return store.InTransactionAsync<AdminCapabilitiesRow>(async ct =>
        {
            await store.LockOwnerFenceAsync(ct);
            var (actor, target) = await store.LockIdentitiesAsync(caller.AdminId, targetId, ct);
            var session = await store.LockSessionAsync(caller, ct);
            var now = clock.Time.GetUtcNow();
            if (AdminCapabilityAccess.CheckAuthority(caller, actor, session, now) is { } error)
            {
                return AdminCapabilityAccess.Deny(store, audit, caller, now, error);
            }

            if (CheckMutationSession(caller, session!, now) is { } refusal)
            {
                return AdminCapabilityAccess.Deny(store, audit, caller, now, refusal);
            }

            return await ChangeLockedAsync(caller, session!, target, request, now, ct);
        }, token);
    }

    private async Task<ErrorOr<AdminCapabilitiesRow>> ChangeLockedAsync(AdminSessionCaller caller, AdminSession session,
        AdminIdentity? target, AdminCapabilityUpdate? request, DateTimeOffset now, CancellationToken token)
    {
        if (request is not { Confirmed: true, ExpectedVersion: > 0 }
            || !AdminCapabilityNames.TryParse(request.Capabilities, out var grants)
            || AdminCapabilityReasons.ParseReason(request.Reason) is not { } reason)
        {
            return AdminCapabilityAccess.Deny(store, audit, caller, now,
                (Errors.Admin.CapabilityUpdateInvalid, AuditReason.RequestRejected));
        }

        if (target is not { DeactivatedAt: null })
        {
            return AdminCapabilityAccess.Deny(store, audit, caller, now,
                (Errors.Admin.CapabilityTargetUnavailable, AuditReason.ScopeUnavailable));
        }

        if (target.Version != request.ExpectedVersion)
        {
            return AdminCapabilityAccess.Deny(store, audit, caller, now,
                (Errors.Admin.CapabilityVersionConflict, AuditReason.RequestRejected));
        }

        if (target.Capabilities == grants && !request.Disable)
        {
            return AdminCapabilityAccess.ToRow(target, caller.AdminId);
        }

        var owner = grants.HasFlag(AdminCapability.PlatformOwner);
        if (owner && !target.IsPlatformOwner && (target.MfaEnrolledAt is null || request.Disable))
        {
            return AdminCapabilityAccess.Deny(store, audit, caller, now,
                (Errors.Admin.OwnerRequiresMfa, AuditReason.RequestRejected));
        }

        if (target.IsPlatformOwner && (!owner || request.Disable) && !await store.HasOtherRecoverableOwnerAsync(target.Id, token))
        {
            return AdminCapabilityAccess.Deny(store, audit, caller, now,
                (Errors.Admin.CapabilityLastRecoverableOwner, AuditReason.LastRecoverableOwner));
        }

        var sessions = await store.LockTargetSessionsAsync(target.Id, token);
        now = clock.Time.GetUtcNow();
        if (CheckMutationSession(caller, session, now) is { } refusal)
        {
            return AdminCapabilityAccess.Deny(store, audit, caller, now, refusal);
        }

        var before = Reference(target);
        target.UpdateCapabilities(grants, request.Disable, now);
        await store.RevokeSessionsAsync(sessions, now, token);
        await store.FlushAsync(token);
        var action = request.Disable ? BootstrapAuditAction.AdminDisabled : BootstrapAuditAction.AdminCapabilitiesChanged;
        store.Add(audit.Create(action, now, AuditActor.Administrator, reason, caller.AdminId,
            before: before, after: Reference(target)));
        return AdminCapabilityAccess.ToRow(target, caller.AdminId);
    }

    private static (Error Error, AuditReason Reason)? CheckMutationSession(
        AdminSessionCaller caller, AdminSession session, DateTimeOffset now)
    {
        if (now >= caller.AccessExpiresAt || !session.IsLiveAt(now))
        {
            return (Errors.Admin.SessionEnded, AuditReason.ScopeUnavailable);
        }

        if (!new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
        {
            return (Errors.Admin.CapabilityRecentMfaRequired, AuditReason.RecentMfaRequired);
        }

        return null;
    }

    private static AuditReference Reference(AdminIdentity admin) =>
        new(AuditTarget.Administrator, admin.Id,
            admin.DeactivatedAt is not null ? AuditState.Disabled
                : admin.MfaEnrolledAt is not null ? AuditState.MfaEnrolled : AuditState.MfaPending,
            admin.Version, Capabilities: admin.Capabilities);
}
