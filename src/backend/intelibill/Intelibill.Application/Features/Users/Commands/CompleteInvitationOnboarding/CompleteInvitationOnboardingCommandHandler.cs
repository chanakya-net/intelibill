using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Auth.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Users.Commands.CompleteInvitationOnboarding;

public sealed class CompleteInvitationOnboardingCommandHandler(
    IMembershipAuthorityRepository authority,
    ITenantWriteScope tenantScope,
    IShopLicenceFence fence,
    IPasswordHasher passwordHasher,
    IAuthSessionService sessions,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<AuthResult>> HandleAsync(
        CompleteInvitationOnboardingCommand command,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        await using var transaction = await authority.BeginAsync(cancellationToken);

        // Shared identity advisory lock first: serializes with email enrollment, email change,
        // invitation resend, abandoned-placeholder cleanup, and competing shop activations.
        await authority.AcquireIdentityLockAsync(cancellationToken);

        var offer = await authority.PeekInvitationAsync(command.InvitationId, cancellationToken);
        if (offer is null || !offer.IsPending(now) || !InvitationTokens.Matches(offer.TokenHash, command.Token))
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        // Enter transaction-local tenant scope only after the invitation proof is validated.
        await tenantScope.EnterAsync(offer.ShopId, cancellationToken);
        var licence = await fence.EnterAsync(offer.ShopId, LicenceAction.OperationalCapacity, cancellationToken);

        var existingAtPeek = await authority.FindUserByEmailAsync(offer.Email, cancellationToken);
        await authority.LockUsersAsync(CollectUsersToLock(offer, existingAtPeek), cancellationToken);
        if (!await authority.LockShopAsync(offer.ShopId, cancellationToken))
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        var locked = await LockInvitationAndCheckInviterAsync(command, now, cancellationToken);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var invitation = locked.Value;

        var resolution = await ResolvePendingAccountAsync(invitation, cancellationToken);
        if (resolution.IsError)
        {
            return resolution.Errors;
        }

        var pendingUser = resolution.Value;

        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.SuspensionDenial() is { } denied)
        {
            return denied;
        }

        var existingMembership = await authority.LockMembershipAsync(invitation.ShopId, pendingUser.Id, cancellationToken);
        var decidedAt = clock.GetUtcNow();
        if (!invitation.IsPending(decidedAt))
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        if (existingMembership is not { IsActive: true }
            && await SeatDenialAsync(licence.Value, invitation.ShopId, cancellationToken) is { } full)
        {
            return full;
        }

        var shop = await authority.FindShopAsync(invitation.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        var auth = await ActivateAndIssueSessionAsync(
            pendingUser, shop, (invitation, existingMembership), command.Password, decidedAt, cancellationToken);

        return await authority.CommitAsync(cancellationToken) ? auth : Errors.Users.InvitationRequiresSignIn;
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ShopInvitation>> LockInvitationAndCheckInviterAsync(
        CompleteInvitationOnboardingCommand command,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var invitation = await authority.LockInvitationAsync(command.InvitationId, cancellationToken);
        if (invitation is null || !invitation.IsPending(now) || !InvitationTokens.Matches(invitation.TokenHash, command.Token))
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        var inviter = await authority.LockMembershipAsync(invitation.ShopId, invitation.InvitedByUserId, cancellationToken);
        if (!IsInviterAuthorityCurrent(inviter, invitation))
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        return invitation;
    }

    private async Task<ErrorOr<User>> ResolvePendingAccountAsync(ShopInvitation invitation, CancellationToken ct)
    {
        if (await authority.FindUserByEmailAsync(invitation.Email, ct) is not null)
        {
            return Errors.Users.InvitationRequiresSignIn;
        }

        if (invitation.PendingUserId is not { } pendingUserId)
        {
            return Errors.Users.InvitationRequiresSignIn;
        }

        var pendingUser = await authority.FindUserAsync(pendingUserId, ct);
        if (pendingUser is null
            || !pendingUser.IsPendingInvitation
            || !string.Equals(pendingUser.PendingInvitationEmail, invitation.Email, StringComparison.Ordinal))
        {
            return Errors.Users.InvitationRequiresSignIn;
        }

        return pendingUser;
    }

    private async Task<AuthResult> ActivateAndIssueSessionAsync(
        User pendingUser,
        Shop shop,
        (ShopInvitation Invitation, ShopMembership? ExistingMembership) access,
        string password,
        DateTimeOffset decidedAt,
        CancellationToken ct)
    {
        var (invitation, existingMembership) = access;

        pendingUser.ActivateFromInvitation(invitation.Email, passwordHasher.Hash(password));

        var wasInactive = existingMembership is { IsActive: false };
        var membership = existingMembership;
        if (membership is null)
        {
            membership = ShopMembership.Create(invitation.ShopId, pendingUser.Id, invitation.Role, isDefault: true);
            shop.AddMembership(membership);
            pendingUser.AddShopMembership(membership);
            await authority.AddMembershipAsync(membership, ct);
        }
        else if (!membership.IsActive)
        {
            membership.Reinstate(invitation.Role);
            shop.AddMembership(membership);
        }

        // Anonymous onboarding has no session user or role; carry the invitee and target-shop role explicitly.
        invitation.Accept(
            pendingUser.Id,
            decidedAt,
            membership.Role,
            membership.Id,
            viaOnboarding: true,
            reinstated: wasInactive);

        var proof = AuthenticationProof.FromInvitationActivation(
            pendingUser.Id,
            pendingUser.SecurityVersion,
            invitation.Id,
            decidedAt);

        return await sessions.IssueForProvedAccountAsync(pendingUser, proof, preferredShopId: invitation.ShopId, ct);
    }

    private static List<Guid> CollectUsersToLock(ShopInvitation offer, User? existingOwner)
    {
        var ids = new List<Guid> { offer.InvitedByUserId };
        if (offer.PendingUserId is { } pendingId)
        {
            ids.Add(pendingId);
        }

        if (existingOwner is not null)
        {
            ids.Add(existingOwner.Id);
        }

        return ids;
    }

    private static bool IsInviterAuthorityCurrent(ShopMembership? inviter, ShopInvitation invitation) =>
        inviter is not null
        && inviter.IsActive
        && inviter.Role == ShopRole.Owner
        && inviter.AuthorityVersion == invitation.InviterAuthorityVersion;

    // Public onboarding never discloses shop seat usage counts.
    private async Task<Error?> SeatDenialAsync(ShopLicenceLease lease, Guid shopId, CancellationToken ct) =>
        MemberSeatPolicy.Applies(lease)
            ? MemberSeatPolicy.AdmissionDenial(lease, await authority.CountActiveMembersAsync(shopId, ct), discloseUsage: false)
            : null;
}
