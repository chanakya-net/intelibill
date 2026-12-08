using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Maps account-scoped identity domain events into <see cref="StagedIdentityAuditEvent"/> rows
/// written to <c>identity_audit_outbox</c>. Copies only non-personal identifiers; never copies
/// emails, phone numbers, tokens, or password-reset links.
/// </summary>
public sealed class IdentityAuditActionMapProvider : IAuditDomainEventMapProvider
{
    public void Configure(AuditActionMapBuilder builder)
    {
        builder.MapIdentity<UserRegisteredEvent>(e => new StagedIdentityAuditEvent(
            e.UserId,
            AuditActions.UserRegistered,
            AuditCategory.Access,
            new AuditEntityRef("User", e.UserId.ToString("D")),
            ActorOverride: new AuditActor(AuditActorKind.User, e.UserId, null, null)));

        builder.MapIdentity<PasswordResetRequestedEvent>(e => new StagedIdentityAuditEvent(
            e.UserId,
            AuditActions.UserPasswordResetRequested,
            AuditCategory.Access,
            new AuditEntityRef("User", e.UserId.ToString("D")),
            ActorOverride: new AuditActor(AuditActorKind.User, e.UserId, null, null)));
    }
}
