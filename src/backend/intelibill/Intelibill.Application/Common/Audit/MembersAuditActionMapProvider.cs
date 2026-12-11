using System.Globalization;
using Intelibill.Application.Features.Users;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Maps shop member and invitation domain events into <see cref="AuditCategory.Access"/> audit
/// events carrying locked target-shop actor roles (or the invitee for anonymous onboarding) and
/// strictly non-personal summaries (Change 6).
/// </summary>
public sealed class MembersAuditActionMapProvider : IAuditDomainEventMapProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditActionMapBuilder builder)
    {
        builder.Map<ShopMemberInvitedDomainEvent>(MapMemberInvited);
        builder.Map<ShopInvitationRevokedDomainEvent>(MapInvitationRevoked);
        builder.Map<ShopInvitationAcceptedDomainEvent>(MapInvitationAccepted);
        builder.MapMany<ShopMembershipAuthorityChangedDomainEvent>(MapMembershipAuthorityChanged);
    }
#pragma warning restore CA1062

    private static AuditMappedEvent MapMemberInvited(ShopMemberInvitedDomainEvent domainEvent)
    {
        var entity = new AuditEntityRef("ShopInvitation", domainEvent.InvitationId.ToString("D"));
        var summary = new Dictionary<string, string?>
        {
            ["invitedRole"] = MembershipAuthority.ToRoleLabel(domainEvent.InvitedRole),
            ["expiresAt"] = domainEvent.ExpiresAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            ["provisionsPendingAccount"] = domainEvent.ProvisionsPendingAccount ? "true" : "false",
        };
        var actorOverride = domainEvent.ActorRole is { } role
            ? new AuditActor(AuditActorKind.User, domainEvent.ActorUserId, MembershipAuthority.ToRoleLabel(role), null)
            : null;

        return new AuditMappedEvent(
            new StagedAuditEvent(
                domainEvent.ShopId,
                AuditActions.MemberInvited,
                AuditCategory.Access,
                entity,
                Summary: summary,
                ActorOverride: actorOverride));
    }

    private static AuditMappedEvent MapInvitationRevoked(ShopInvitationRevokedDomainEvent domainEvent)
    {
        var entity = new AuditEntityRef("ShopInvitation", domainEvent.InvitationId.ToString("D"));
        var summary = new Dictionary<string, string?>
        {
            ["invitedRole"] = MembershipAuthority.ToRoleLabel(domainEvent.InvitedRole),
            ["reason"] = domainEvent.Reason,
        };
        var actorOverride = domainEvent.ActorUserId is { } actorUserId && domainEvent.ActorRole is { } role
            ? new AuditActor(AuditActorKind.User, actorUserId, MembershipAuthority.ToRoleLabel(role), null)
            : null;

        return new AuditMappedEvent(
            new StagedAuditEvent(
                domainEvent.ShopId,
                AuditActions.InvitationRevoked,
                AuditCategory.Access,
                entity,
                Summary: summary,
                ActorOverride: actorOverride));
    }

    private static AuditMappedEvent MapInvitationAccepted(ShopInvitationAcceptedDomainEvent domainEvent)
    {
        var entity = new AuditEntityRef("ShopInvitation", domainEvent.InvitationId.ToString("D"));
        var summary = new Dictionary<string, string?>
        {
            ["memberUserId"] = domainEvent.AcceptedByUserId.ToString("D"),
            ["membershipId"] = domainEvent.MembershipId?.ToString("D"),
            ["role"] = MembershipAuthority.ToRoleLabel(domainEvent.Role),
            ["viaOnboarding"] = domainEvent.ViaOnboarding ? "true" : "false",
            ["reinstated"] = domainEvent.Reinstated ? "true" : "false",
        };
        var actorOverride = new AuditActor(
            AuditActorKind.User,
            domainEvent.AcceptedByUserId,
            MembershipAuthority.ToRoleLabel(domainEvent.ActorRole),
            null);

        return new AuditMappedEvent(
            new StagedAuditEvent(
                domainEvent.ShopId,
                AuditActions.InvitationAccepted,
                AuditCategory.Access,
                entity,
                Summary: summary,
                ActorOverride: actorOverride));
    }

    private static IReadOnlyList<AuditMappedEvent> MapMembershipAuthorityChanged(
        ShopMembershipAuthorityChangedDomainEvent domainEvent)
    {
        var events = new List<AuditMappedEvent>(2);
        var entity = new AuditEntityRef("ShopMembership", domainEvent.MembershipId.ToString("D"));
        var actorOverride = new AuditActor(
            AuditActorKind.User,
            domainEvent.ActorUserId,
            MembershipAuthority.ToRoleLabel(domainEvent.ActorRole),
            null);
        var version = domainEvent.AuthorityVersion.ToString(CultureInfo.InvariantCulture);

        if (domainEvent.PreviousRole != domainEvent.NewRole)
        {
            events.Add(BuildRoleChangedEvent(domainEvent, entity, actorOverride, version));
        }

        if (domainEvent.PreviousStatus != domainEvent.NewStatus)
        {
            events.Add(BuildStatusChangedEvent(domainEvent, entity, actorOverride, version));
        }

        return events;
    }

    private static AuditMappedEvent BuildRoleChangedEvent(
        ShopMembershipAuthorityChangedDomainEvent domainEvent,
        AuditEntityRef entity,
        AuditActor actorOverride,
        string version)
    {
        var fromRole = MembershipAuthority.ToRoleLabel(domainEvent.PreviousRole);
        var toRole = MembershipAuthority.ToRoleLabel(domainEvent.NewRole);
        var summary = new Dictionary<string, string?>
        {
            ["memberUserId"] = domainEvent.TargetUserId.ToString("D"),
            ["fromRole"] = fromRole,
            ["toRole"] = toRole,
            ["status"] = domainEvent.NewStatus.ToString(),
            ["authorityVersion"] = version,
        };

        return new AuditMappedEvent(
            new StagedAuditEvent(
                domainEvent.ShopId,
                AuditActions.MemberRoleChanged,
                AuditCategory.Access,
                entity,
                Changes: [new AuditFieldChange("Role", fromRole, toRole)],
                Summary: summary,
                ActorOverride: actorOverride));
    }

    private static AuditMappedEvent BuildStatusChangedEvent(
        ShopMembershipAuthorityChangedDomainEvent domainEvent,
        AuditEntityRef entity,
        AuditActor actorOverride,
        string version)
    {
        var statusAction = domainEvent.NewStatus switch
        {
            MembershipStatus.Removed => AuditActions.MemberRemoved,
            MembershipStatus.Suspended => AuditActions.MemberSuspended,
            MembershipStatus.Active => AuditActions.MemberReactivated,
            _ => AuditActions.MemberRemoved,
        };
        var fromStatus = domainEvent.PreviousStatus.ToString();
        var toStatus = domainEvent.NewStatus.ToString();
        var summary = new Dictionary<string, string?>
        {
            ["memberUserId"] = domainEvent.TargetUserId.ToString("D"),
            ["fromStatus"] = fromStatus,
            ["toStatus"] = toStatus,
            ["role"] = MembershipAuthority.ToRoleLabel(domainEvent.NewRole),
            ["authorityVersion"] = version,
        };

        return new AuditMappedEvent(
            new StagedAuditEvent(
                domainEvent.ShopId,
                statusAction,
                AuditCategory.Access,
                entity,
                Changes: [new AuditFieldChange("Status", fromStatus, toStatus)],
                Summary: summary,
                ActorOverride: actorOverride));
    }
}
