using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IShopRepository : IRepository<Shop>
{
    Task PublishRegistrationAsync(Shop shop, CancellationToken ct);
    Task<IReadOnlyList<ShopRegistrationStatus>> ReadRegistrationsAsync(Guid userId, CancellationToken ct);

    Task<IReadOnlyList<ShopMembership>> GetMembershipsForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ShopMembership?> GetMembershipAsync(Guid userId, Guid shopId, CancellationToken cancellationToken = default);
    Task<ShopMembership?> GetDefaultMembershipAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ShopMembership?> GetMostRecentlyUsedMembershipAsync(Guid userId, CancellationToken cancellationToken = default);
    /// <summary>The user's role in the shop if their membership is active now, read untracked so it is never a stale cached copy.</summary>
    Task<ShopRole?> GetActiveRoleAsync(Guid userId, Guid shopId, CancellationToken cancellationToken = default);
    Task<Shop?> GetCurrentForSetupAsync(Guid shopId, CancellationToken cancellationToken = default);
    Task<bool> HasMembershipHistoryAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> UserHasMembershipAsync(Guid userId, Guid shopId, CancellationToken cancellationToken = default);
    Task ClearDefaultForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<Shop?> GetByIdWithMembersAsync(Guid shopId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ShopMembership>> GetMembershipsForUsersInShopsAsync(
        IReadOnlyList<Guid> userIds,
        IReadOnlyList<Guid> shopIds,
        CancellationToken cancellationToken = default);
    Task AddMembershipAsync(ShopMembership membership, CancellationToken cancellationToken = default);
    void RemoveMembership(ShopMembership membership);
}

public sealed record ShopRegistrationStatus(Guid ShopId, string ShopReference, string? RegistrationStatus);
