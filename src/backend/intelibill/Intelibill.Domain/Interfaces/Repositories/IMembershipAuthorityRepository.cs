using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

/// <summary>
/// One transaction boundary for every shop-authority transition: role and status changes,
/// invitation issue, revocation and acceptance.
/// </summary>
/// <remarks>
/// Callers acquire locks in a single order — the relevant <c>users</c> rows in ascending id order,
/// then the <c>shops</c> root, then the membership and invitation rows in ascending id order — so
/// concurrent transitions on the same shop serialise instead of deadlocking, and every authority
/// decision is re-read after the locks are held rather than trusted from a request claim.
/// Plan 40's ownership transfer joins the same protocol.
/// </remarks>
public interface IMembershipAuthorityRepository
{
    Task<IAsyncDisposable> BeginAsync(CancellationToken ct);

    /// <summary>
    /// Acquires the shared cross-replica identity advisory lock used by email enrollment, email
    /// change, phone challenges, pending-user provisioning, activation, and abandoned cleanup.
    /// Must be called before account or shop row locks.
    /// </summary>
    Task AcquireIdentityLockAsync(CancellationToken ct);

    /// <summary>Locks the given accounts in ascending id order. Missing ids are ignored.</summary>
    Task LockUsersAsync(IReadOnlyList<Guid> userIds, CancellationToken ct);

    /// <summary>Locks the shop root. False when no such shop exists.</summary>
    Task<bool> LockShopAsync(Guid shopId, CancellationToken ct);

    /// <summary>
    /// Loads one membership for update, with its account attached. Returns rows in every status so
    /// callers can distinguish "never a member" from "suspended" or "removed".
    /// </summary>
    Task<ShopMembership?> LockMembershipAsync(Guid shopId, Guid userId, CancellationToken ct);

    /// <summary>
    /// Locks one account within a short budget, for callers already holding the shop licence fence.
    /// A shared lock still blocks authority changes and leaves foreign-key checks free to proceed.
    /// A timeout leaves the transaction usable with the caller's lock timeout in place.
    /// </summary>
    Task<RowLockOutcome> TryLockUserAsync(Guid userId, bool forShare, CancellationToken ct);

    /// <summary>Locks the shop root exclusively within the same budget as <see cref="TryLockUserAsync"/>.</summary>
    Task<RowLockOutcome> TryLockShopAsync(Guid shopId, CancellationToken ct);

    /// <summary>
    /// Locks the shop root within the same budget as <see cref="TryLockUserAsync"/>.
    /// Shared locks serialize tax-profile reads during issuance and offline grants against exclusive owner writes.
    /// </summary>
    Task<RowLockOutcome> TryLockShopAsync(Guid shopId, bool forShare, CancellationToken ct);

    /// <summary>Locks one membership row within the same budget as <see cref="TryLockUserAsync"/>.</summary>
    Task<RowLockOutcome> TryLockMembershipAsync(Guid shopId, Guid userId, CancellationToken ct);

    /// <summary>
    /// Counts the shop's Active memberships (every role, one row per person). Serialized only when
    /// read after <see cref="LockShopAsync"/>: every seat-consuming transition holds that lock.
    /// </summary>
    Task<int> CountActiveMembersAsync(Guid shopId, CancellationToken ct);

    Task<User?> FindUserAsync(Guid userId, CancellationToken ct);

    Task<ShopMembership?> FindMembershipAsync(Guid shopId, Guid userId, CancellationToken ct);

    Task<User?> FindUserByEmailAsync(string normalizedEmail, CancellationToken ct);

    Task<User?> FindPendingUserByEmailAsync(string normalizedEmail, CancellationToken ct);

    Task<Shop?> FindShopAsync(Guid shopId, CancellationToken ct);

    void AddUser(User user);

    /// <summary>
    /// Retires abandoned invitation placeholder rows that have no live invitation, no credentials,
    /// no memberships, and no sessions once their last linked invitation stopped being pending at
    /// or before <paramref name="abandonedCutoff"/>. Clears nullable invitation references while
    /// preserving invitation audit history.
    /// </summary>
    Task<int> CleanupAbandonedPendingUsersAsync(
        DateTimeOffset now,
        DateTimeOffset abandonedCutoff,
        int batchSize,
        CancellationToken ct);

    /// <summary>
    /// Reads one invitation without locking, so a caller can learn which accounts and shop the
    /// authority-lock protocol has to cover before it starts taking locks.
    /// </summary>
    Task<ShopInvitation?> PeekInvitationAsync(Guid invitationId, CancellationToken ct);

    Task<ShopInvitation?> LockInvitationAsync(Guid invitationId, CancellationToken ct);

    Task<IReadOnlyList<ShopInvitation>> GetInvitationsForShopAsync(Guid shopId, CancellationToken ct);

#pragma warning disable IB1004 // Preserve interface and implementation signatures.
    /// <summary>
    /// Voids every still-pending invitation to one shop, optionally narrowed to one address. Used
    /// when a new invitation supersedes an old one and when an authority change invalidates grants
    /// issued under the previous authority.
    /// </summary>
    Task RevokePendingInvitationsAsync(
        Guid shopId,
        string? email,
        DateTimeOffset now,
        CancellationToken ct,
        Guid? actorUserId = null,
        ShopRole? actorRole = null,
        string reason = "Revoked");
#pragma warning restore IB1004

    Task<int> CountRecentInvitationsAsync(Guid shopId, DateTimeOffset since, CancellationToken ct);

    void AddInvitation(ShopInvitation invitation);

    Task AddMembershipAsync(ShopMembership membership, CancellationToken ct);

    /// <summary>Commits the transaction. False when a concurrent writer won the race.</summary>
    Task<bool> CommitAsync(CancellationToken ct);
}
