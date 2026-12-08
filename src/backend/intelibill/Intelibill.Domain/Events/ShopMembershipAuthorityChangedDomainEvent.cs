using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ShopMembershipAuthorityChangedDomainEvent(
    Guid ShopId,
    Guid MembershipId,
    Guid TargetUserId,
    ShopRole PreviousRole,
    ShopRole NewRole,
    MembershipStatus PreviousStatus,
    MembershipStatus NewStatus,
    long AuthorityVersion,
    Guid ActorUserId,
    ShopRole ActorRole) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}
