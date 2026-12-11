using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

/// <summary>
/// A single-use offer of a shop-scoped role to one verified email address. An invitation grants
/// nothing: only acceptance by the account that owns that verified address creates or reinstates a
/// membership, and only while the inviter still holds ownership of the shop.
/// </summary>
public sealed class ShopInvitation : BaseEntity
{
    public Guid ShopId { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public ShopRole Role { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public Guid InvitedByUserId { get; private set; }

    /// <summary>
    /// The inviter's membership authority version at issue time. An invitation issued under a role
    /// or ownership that has since changed is treated as void rather than honoured.
    /// </summary>
    public long InviterAuthorityVersion { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? AcceptedByUserId { get; private set; }
    /// <summary>
    /// Bound placeholder user created for a previously unknown email address. Null for invitations
    /// sent to an existing account or legacy links that use the sign-in acceptance flow.
    /// </summary>
    public Guid? PendingUserId { get; private set; }

    private ShopInvitation() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on email would change exception behavior.
    public static ShopInvitation Create(
        Guid shopId,
        string email,
        ShopRole role,
        string tokenHash,
        Guid invitedByUserId,
        long inviterAuthorityVersion,
        DateTimeOffset expiresAt,
        Guid? pendingUserId = null,
        ShopRole? actorRole = null)
    {
        var invitation = new ShopInvitation
        {
            ShopId = shopId,
            Email = email.Trim().ToLowerInvariant(),
            Role = role,
            TokenHash = tokenHash,
            InvitedByUserId = invitedByUserId,
            InviterAuthorityVersion = inviterAuthorityVersion,
            ExpiresAt = expiresAt,
            PendingUserId = pendingUserId,
        };

        invitation.AddDomainEvent(new ShopMemberInvitedDomainEvent(
            invitation.ShopId,
            invitation.Id,
            invitation.Role,
            invitation.InvitedByUserId,
            actorRole,
            invitation.ExpiresAt,
            invitation.PendingUserId.HasValue));

        return invitation;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

    public void ClearPendingUser()
    {
        PendingUserId = null;
    }

    public bool IsPending(DateTimeOffset now) =>
        AcceptedAt is null && RevokedAt is null && ExpiresAt > now;

    public void Accept(
        Guid userId,
        DateTimeOffset now,
        ShopRole? actorRole = null,
        Guid? membershipId = null,
        bool viaOnboarding = false,
        bool reinstated = false)
    {
        AcceptedAt = now;
        AcceptedByUserId = userId;
        UpdatedAt = now;

        AddDomainEvent(new ShopInvitationAcceptedDomainEvent(
            ShopId,
            Id,
            userId,
            membershipId,
            Role,
            actorRole ?? Role,
            viaOnboarding,
            reinstated));
    }

    public void Revoke(
        DateTimeOffset now,
        Guid? actorUserId = null,
        ShopRole? actorRole = null,
        string reason = "Revoked")
    {
        RevokedAt = now;
        UpdatedAt = now;

        AddDomainEvent(new ShopInvitationRevokedDomainEvent(
            ShopId,
            Id,
            Role,
            actorUserId,
            actorRole,
            reason));
    }

    public string DescribeStatus(DateTimeOffset now) =>
        AcceptedAt is not null ? "Accepted"
        : RevokedAt is not null ? "Revoked"
        : ExpiresAt <= now ? "Expired"
        : "Pending";
}
