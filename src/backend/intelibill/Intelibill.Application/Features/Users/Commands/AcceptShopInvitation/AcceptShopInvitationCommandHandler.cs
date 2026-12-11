using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Users.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Users.Commands.AcceptShopInvitation;

public sealed class AcceptShopInvitationCommandHandler(
    IMembershipAuthorityRepository authority,
    TimeProvider clock,
    ITenantWriteScope tenantScope,
    IShopLicenceFence fence,
    ILiveSessionAuthority sessions)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<MembershipDto>> HandleAsync(
        AcceptShopInvitationCommand command,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await authority.BeginAsync(cancellationToken);

        // Unlocked read first, only to learn which accounts and shop the lock protocol covers.
        var offer = await authority.PeekInvitationAsync(command.InvitationId, cancellationToken);
        if (ValidatePeekedOffer(offer, command.Token, now) is { } offerError)
        {
            return offerError;
        }

        await tenantScope.EnterAsync(offer!.ShopId, cancellationToken);
        var licence = await fence.EnterAsync(offer.ShopId, LicenceAction.OperationalCapacity, cancellationToken);

        await authority.LockUsersAsync([command.ActorUserId, offer.InvitedByUserId], cancellationToken);
        if (!await IsLiveAsync(command, cancellationToken))
        {
            return Errors.Auth.SessionInvalidated;
        }

        if (!await authority.LockShopAsync(offer.ShopId, cancellationToken))
        {
            return Errors.Shop.ShopNotFound;
        }

        var offerDetails = await LockAndValidateInvitationAsync(command, now, licence, cancellationToken);
        if (offerDetails.IsError)
        {
            return offerDetails.Errors;
        }

        var (actor, invitation) = offerDetails.Value;

        var membership = await authority.LockMembershipAsync(invitation.ShopId, command.ActorUserId, cancellationToken);
        if (!await IsLiveAsync(command, cancellationToken))
        {
            return Errors.Auth.SessionInvalidated;
        }

        var decidedAt = clock.GetUtcNow();
        if (!invitation.IsPending(decidedAt))
        {
            return Errors.Users.InvitationNotAcceptable;
        }

        if (membership is not { IsActive: true }
            && await SeatDenialAsync(licence.Value, invitation.ShopId, cancellationToken) is { } full)
        {
            return full;
        }

        var wasInactive = membership is { IsActive: false };
        membership = await SeatMemberAsync(command, actor, invitation, membership, cancellationToken);
        invitation.Accept(
            command.ActorUserId,
            decidedAt,
            membership.Role,
            membership.Id,
            viaOnboarding: false,
            reinstated: wasInactive);

        if (!await authority.CommitAsync(cancellationToken))
        {
            return Errors.Users.InvitationNotAcceptable;
        }

        return ToDto(actor, membership);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<(User Actor, ShopInvitation Invitation)>> LockAndValidateInvitationAsync(
        AcceptShopInvitationCommand command,
        DateTimeOffset now,
        ErrorOr<ShopLicenceLease> licence,
        CancellationToken cancellationToken)
    {
        var actor = await authority.FindUserAsync(command.ActorUserId, cancellationToken);
        if (actor is null || !actor.IsLoginEnabled)
        {
            return Errors.Auth.UserNotFound;
        }

        var invitation = await authority.LockInvitationAsync(command.InvitationId, cancellationToken);
        if (ValidateLockedInvitation(actor, invitation, command, now) is { } invitationError)
        {
            return invitationError;
        }

        var inviter = await authority.LockMembershipAsync(invitation!.ShopId, invitation.InvitedByUserId, cancellationToken);
        if (!IsInviterAuthorityCurrent(inviter, invitation))
        {
            return Errors.Users.InvitationNotAcceptable;
        }

        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.SuspensionDenial() is { } denied)
        {
            return denied;
        }

        return (actor, invitation);
    }

    private static Error? ValidatePeekedOffer(ShopInvitation? offer, string token, DateTimeOffset now)
    {
        if (offer is null)
        {
            return Errors.Users.InvitationNotFound;
        }

        return offer.IsPending(now) && InvitationTokens.Matches(offer.TokenHash, token)
            ? null
            : Errors.Users.InvitationNotAcceptable;
    }

    private static Error? ValidateLockedInvitation(
        User actor,
        ShopInvitation? invitation,
        AcceptShopInvitationCommand command,
        DateTimeOffset now)
    {
        if (invitation is null)
        {
            return Errors.Users.InvitationNotFound;
        }

        return InvitationRefusal(actor, invitation, command, now);
    }

    private static Error? InvitationRefusal(
        User actor,
        ShopInvitation invitation,
        AcceptShopInvitationCommand command,
        DateTimeOffset now)
    {
        // Ownership of the account comes before ownership of the offer: the token alone proves
        // nothing without the verified address the offer was sent to.
        if (actor.Email is null || !actor.IsEmailVerified)
        {
            return Errors.Users.InvitationRequiresVerifiedEmail;
        }

        if (!string.Equals(actor.Email, invitation.Email, StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Users.InvitationWrongAccount;
        }

        if (!invitation.IsPending(now) || !InvitationTokens.Matches(invitation.TokenHash, command.Token))
        {
            return Errors.Users.InvitationNotAcceptable;
        }

        return null;
    }

    private static bool IsInviterAuthorityCurrent(ShopMembership? inviter, ShopInvitation invitation) =>
        inviter is not null
        && inviter.IsActive
        && inviter.Role == ShopRole.Owner
        && inviter.AuthorityVersion == invitation.InviterAuthorityVersion;

    private async Task<ShopMembership> SeatMemberAsync(
        AcceptShopInvitationCommand command,
        User actor,
        ShopInvitation invitation,
        ShopMembership? membership,
        CancellationToken cancellationToken)
    {
        if (membership is null)
        {
            membership = ShopMembership.Create(invitation.ShopId, command.ActorUserId, invitation.Role, isDefault: false);
            // Added through the account as well, so the operator-recovery marker that protects a
            // member's business access is set where it always is.
            actor.AddShopMembership(membership);
            await authority.AddMembershipAsync(membership, cancellationToken);
        }
        else if (!membership.IsActive)
        {
            membership.Reinstate(invitation.Role);
        }

        return membership;
    }

    private static MembershipDto ToDto(User actor, ShopMembership membership)
    {
        var fullName = $"{actor.FirstName} {actor.LastName}".Trim();
        var displayName = string.IsNullOrWhiteSpace(fullName)
            ? actor.Email ?? actor.PhoneNumber ?? string.Empty
            : fullName;

        return new(
            membership.UserId,
            membership.ShopId,
            displayName,
            MembershipAuthority.ToRoleLabel(membership.Role),
            membership.Status.ToString(),
            membership.AuthorityVersion);
    }

    private async Task<bool> IsLiveAsync(AcceptShopInvitationCommand command, CancellationToken ct) =>
        command.Session is { } session && session.UserId == command.ActorUserId
        && await sessions.IsValidAsync(session, ct);

    // Counted under the shop root lock taken above, so a concurrent admission cannot share the seat.
    // The invitee is not yet an authority in the shop, so usage figures are withheld.
    private async Task<Error?> SeatDenialAsync(ShopLicenceLease lease, Guid shopId, CancellationToken ct) =>
        MemberSeatPolicy.Applies(lease)
            ? MemberSeatPolicy.AdmissionDenial(lease, await authority.CountActiveMembersAsync(shopId, ct), discloseUsage: false)
            : null;
}
