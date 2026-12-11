using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

/// <remarks>
/// The membership lookups here answer "may this person act in that shop", so they return live
/// memberships only. Suspended and removed rows are visible to membership administration through
/// <see cref="IMembershipAuthorityRepository"/> and, for the member list, through
/// <see cref="GetByIdWithMembersAsync"/>.
/// </remarks>
internal sealed partial class ShopRepository(ApplicationDbContext context)
    : RepositoryBase<Shop>(context), IShopRepository
{
    private readonly ApplicationDbContext _context = context;

    public async Task<IReadOnlyList<ShopMembership>> GetMembershipsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships
            .Where(sm => sm.UserId == userId && sm.Status == MembershipStatus.Active)
            .Include(sm => sm.Shop)
            .OrderByDescending(sm => sm.LastUsedAt)
            .ThenByDescending(sm => sm.IsDefault)
            .ToListAsync(cancellationToken);

    public async Task<ShopMembership?> GetMembershipAsync(
        Guid userId,
        Guid shopId,
        CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships
            .Include(sm => sm.Shop)
            .FirstOrDefaultAsync(
                sm => sm.UserId == userId && sm.ShopId == shopId && sm.Status == MembershipStatus.Active,
                cancellationToken);

    public async Task<ShopMembership?> GetDefaultMembershipAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships
            .Include(sm => sm.Shop)
            .FirstOrDefaultAsync(sm => sm.UserId == userId && sm.IsDefault && sm.Status == MembershipStatus.Active, cancellationToken);

    public async Task<ShopMembership?> GetMostRecentlyUsedMembershipAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships
            .Include(sm => sm.Shop)
            .Where(sm => sm.UserId == userId && sm.Status == MembershipStatus.Active)
            .OrderByDescending(sm => sm.LastUsedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<ShopRole?> GetActiveRoleAsync(Guid userId, Guid shopId, CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships
            .AsNoTracking()
            .Where(sm => sm.UserId == userId && sm.ShopId == shopId && sm.Status == MembershipStatus.Active)
            .Select(sm => (ShopRole?)sm.Role)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Shop?> GetCurrentForSetupAsync(Guid shopId, CancellationToken cancellationToken = default)
    {
        var shop = await DbSet.SingleOrDefaultAsync(row => row.Id == shopId, cancellationToken);
        if (shop is not null)
        {
            await _context.Entry(shop).ReloadAsync(cancellationToken);
        }

        return shop;
    }

    public Task<bool> HasMembershipHistoryAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.ShopMemberships.AnyAsync(sm => sm.UserId == userId, cancellationToken);

    public async Task<bool> UserHasMembershipAsync(Guid userId, Guid shopId, CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships.AnyAsync(
            sm => sm.UserId == userId && sm.ShopId == shopId && sm.Status == MembershipStatus.Active,
            cancellationToken);

    public async Task ClearDefaultForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var memberships = await _context.ShopMemberships
            .Where(sm => sm.UserId == userId && sm.IsDefault)
            .ToListAsync(cancellationToken);

        foreach (var membership in memberships)
        {
            membership.SetDefault(false);
        }
    }

    public async Task<Shop?> GetByIdWithMembersAsync(Guid shopId, CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(s => s.Memberships)
            .ThenInclude(sm => sm.User)
            .FirstOrDefaultAsync(s => s.Id == shopId, cancellationToken);

    public async Task<IReadOnlyList<ShopMembership>> GetMembershipsForUsersInShopsAsync(
        IReadOnlyList<Guid> userIds,
        IReadOnlyList<Guid> shopIds,
        CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships
            .Where(sm => userIds.Contains(sm.UserId) && shopIds.Contains(sm.ShopId))
            .ToListAsync(cancellationToken);

    public async Task AddMembershipAsync(ShopMembership membership, CancellationToken cancellationToken = default) =>
        await _context.ShopMemberships.AddAsync(membership, cancellationToken);

    public void RemoveMembership(ShopMembership membership) =>
        _context.ShopMemberships.Remove(membership);
}
