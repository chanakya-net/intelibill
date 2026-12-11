using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Users.DTOs;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Users.Commands.UpdateShopMembership;

public sealed class UpdateShopMembershipCommandHandler(
    IMembershipAuthorityRepository authority,
    TimeProvider clock,
    IShopRepository shops,
    ITenantWriteScope tenantScope,
    IShopLicenceFence fence,
    ILiveSessionAuthority sessions)
{
    // Entry-point classification is conservative. MembershipLicenceActions classifies the
    // specific change using the live status and whether the requested role differs.
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<MembershipDto>> HandleAsync(
        UpdateShopMembershipCommand command,
        CancellationToken cancellationToken)
    {
        var parsed = ParseRequest(command);
        if (parsed.IsError)
        {
            return parsed.Errors;
        }

        var (role, status) = parsed.Value;
        await using var transaction = await authority.BeginAsync(cancellationToken);

        // Establish live authority before entering a target that may differ from the active shop.
        if (await AuthorizeEntryAsync(command, cancellationToken) is { } entryError)
        {
            return entryError;
        }

        await tenantScope.EnterAsync(command.ShopId, cancellationToken);
        var licence = await fence.EnterAsync(command.ShopId, LicenceAction.OperationalCapacity, cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        // Authority-lock protocol: accounts in ascending id order, then the shop root, then the
        // membership rows. Every decision below is re-read while those locks are held.
        await authority.LockUsersAsync([command.ActorUserId, command.TargetUserId], cancellationToken);
        if (!await IsLiveAsync(command, cancellationToken))
        {
            return Errors.Auth.SessionInvalidated;
        }

        if (!await authority.LockShopAsync(command.ShopId, cancellationToken))
        {
            return Errors.Shop.ShopNotFound;
        }

        var memberships = await LockAndValidateMembershipsAsync(command, role, status, licence.Value, cancellationToken);
        if (memberships.IsError)
        {
            return memberships.Errors;
        }

        var (actorMembership, target, action) = memberships.Value;

        var now = clock.GetUtcNow();
        target.ChangeAuthority(role, status, command.ActorUserId, actorMembership!.Role);

        // Any grant still outstanding for this person was issued under the authority that just
        // changed, so it is void in the same transaction as the change that caused it.
        if (target.User?.Email is { Length: > 0 } email)
        {
            await authority.RevokePendingInvitationsAsync(
                command.ShopId,
                email,
                now,
                cancellationToken,
                command.ActorUserId,
                actorMembership.Role,
                "MembershipChanged");
        }

        if (!await authority.CommitAsync(cancellationToken))
        {
            return Errors.Users.MembershipVersionConflict;
        }

        return ToDto(target, action);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<(
        Domain.Entities.ShopMembership? ActorMembership,
        Domain.Entities.ShopMembership Target,
        LicenceAction Action)>> LockAndValidateMembershipsAsync(
        UpdateShopMembershipCommand command,
        ShopRole role,
        MembershipStatus status,
        ShopLicenceLease licence,
        CancellationToken cancellationToken)
    {
        var actorMembership = await authority.LockMembershipAsync(command.ShopId, command.ActorUserId, cancellationToken);
        if (await ValidateLockedActorAsync(actorMembership, command.ActorUserId, cancellationToken) is { } actorError)
        {
            return actorError;
        }

        var target = await authority.LockMembershipAsync(command.ShopId, command.TargetUserId, cancellationToken);
        if (!await IsLiveAsync(command, cancellationToken))
        {
            return Errors.Auth.SessionInvalidated;
        }

        if (ValidateTarget(target, command.ExpectedVersion) is { } targetError)
        {
            return targetError;
        }

        var action = MembershipLicenceActions.For(target!.Status, status, role != target.Role);
        var denial = await ValidateLicenceAndSeatsAsync(
            licence,
            command.ShopId,
            target.Status,
            status,
            action,
            cancellationToken);
        if (denial is { } seatOrLicenceDenial)
        {
            return seatOrLicenceDenial;
        }

        return (actorMembership, target, action);
    }

    private static ErrorOr<(ShopRole Role, MembershipStatus Status)> ParseRequest(UpdateShopMembershipCommand command)
    {
        if (!MembershipAuthority.TryParseAssignableRole(command.Role, out var role))
        {
            return Errors.Users.RoleNotSupported;
        }

        if (!MembershipAuthority.TryParseStatus(command.Status, out var status))
        {
            return Errors.Users.MembershipStatusNotSupported;
        }

        if (command.ActorUserId == command.TargetUserId)
        {
            return Errors.Users.CannotModifyOwnMembership;
        }

        return (role, status);
    }

    private async Task<Error?> AuthorizeEntryAsync(UpdateShopMembershipCommand command, CancellationToken cancellationToken)
    {
        var roleAtEntry = await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, cancellationToken);
        if (roleAtEntry == ShopRole.Owner)
        {
            return null;
        }

        if (roleAtEntry is not null)
        {
            return Errors.Shop.UserIsNotOwner;
        }

        return await shops.GetByIdAsync(command.ShopId, cancellationToken) is null
            ? Errors.Shop.ShopNotFound
            : Errors.Shop.MembershipNotFound;
    }

    private async Task<Error?> ValidateLockedActorAsync(
        Domain.Entities.ShopMembership? actorMembership,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        if (actorMembership is null || !actorMembership.IsActive)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (actorMembership.Role != ShopRole.Owner)
        {
            return Errors.Shop.UserIsNotOwner;
        }

        var actor = await authority.FindUserAsync(actorUserId, cancellationToken);
        return actor is null || !actor.IsLoginEnabled
            ? Errors.Shop.MembershipNotFound
            : null;
    }

    private static Error? ValidateTarget(Domain.Entities.ShopMembership? target, long expectedVersion)
    {
        if (target is null)
        {
            return Errors.Users.MembershipNotFound;
        }

        // Ownership is not administered here, in either direction.
        if (target.Role == ShopRole.Owner)
        {
            return Errors.Users.CannotModifyOwner;
        }

        return target.AuthorityVersion == expectedVersion
            ? null
            : Errors.Users.MembershipVersionConflict;
    }

    private async Task<Error?> ValidateLicenceAndSeatsAsync(
        ShopLicenceLease lease,
        Guid shopId,
        MembershipStatus currentStatus,
        MembershipStatus requestedStatus,
        LicenceAction action,
        CancellationToken cancellationToken)
    {
        if (action != LicenceAction.MemberRemoval && lease.SuspensionDenial() is { } denied)
        {
            return denied;
        }

        // Reinstatement takes a seat; a role change of an Active member or any move out of Active does not.
        if (currentStatus != MembershipStatus.Active && requestedStatus == MembershipStatus.Active)
        {
            return await SeatDenialAsync(lease, shopId, cancellationToken);
        }

        return null;
    }

    private static MembershipDto ToDto(Domain.Entities.ShopMembership target, LicenceAction action) =>
        new(
            target.UserId,
            target.ShopId,
            DisplayName(target.User?.FirstName, target.User?.LastName, target.User?.Email, target.User?.PhoneNumber),
            MembershipAuthority.ToRoleLabel(target.Role),
            target.Status.ToString(),
            target.AuthorityVersion)
        {
            IsSourceAuthorizedRemoval = action == LicenceAction.MemberRemoval,
        };

    private async Task<bool> IsLiveAsync(UpdateShopMembershipCommand command, CancellationToken ct) =>
        command.Session is { } session && session.UserId == command.ActorUserId
        && await sessions.IsValidAsync(session, ct);

    // Counted under the shop root lock taken above. The owner was re-read under lock, so it may see usage.
    private async Task<Error?> SeatDenialAsync(ShopLicenceLease lease, Guid shopId, CancellationToken ct) =>
        MemberSeatPolicy.Applies(lease)
            ? MemberSeatPolicy.AdmissionDenial(lease, await authority.CountActiveMembersAsync(shopId, ct), discloseUsage: true)
            : null;

    private static string DisplayName(string? firstName, string? lastName, string? email, string? phoneNumber)
    {
        var fullName = $"{firstName} {lastName}".Trim();
        return string.IsNullOrWhiteSpace(fullName)
            ? email ?? phoneNumber ?? string.Empty
            : fullName;
    }
}
