using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ShopInvitationAcceptedDomainEvent(
    Guid ShopId,
    Guid InvitationId,
    Guid AcceptedByUserId,
    Guid? MembershipId,
    ShopRole Role,
    ShopRole ActorRole,
    bool ViaOnboarding,
    bool Reinstated) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}
