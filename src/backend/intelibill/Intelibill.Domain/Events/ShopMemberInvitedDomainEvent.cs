using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ShopMemberInvitedDomainEvent(
    Guid ShopId,
    Guid InvitationId,
    ShopRole InvitedRole,
    Guid ActorUserId,
    ShopRole? ActorRole,
    DateTimeOffset ExpiresAt,
    bool ProvisionsPendingAccount) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}
