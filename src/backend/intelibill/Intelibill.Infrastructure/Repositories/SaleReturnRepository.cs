using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class SaleReturnRepository(ApplicationDbContext context)
    : RepositoryBase<SaleReturn>(context), ISaleReturnRepository
{
    private readonly ApplicationDbContext _context = context;

    public async Task<SaleReturn?> GetByIdAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default) =>
        await DbSet.FirstOrDefaultAsync(r => r.ShopId == shopId && r.Id == saleReturnId, cancellationToken);

    public async Task<Guid?> GetSaleIdAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default) =>
        await DbSet
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.Id == saleReturnId)
            .Select(r => (Guid?)r.SaleId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<SaleReturnVoidTarget?> GetVoidTargetAsync(
        Guid shopId,
        Guid saleReturnId,
        CancellationToken cancellationToken = default)
    {
        var row = await DbSet
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.Id == saleReturnId)
            .Select(r => new { r.SaleId, r.CreditNoteReturnPeriod, r.CreditNoteDocument })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        DateOnly? noteMonthStart = row.CreditNoteReturnPeriod is { } period
            ? new GstReturnMonth(period).FirstDay
            : null;
        GstCreditNoteVoidFence? creditNoteFence = row.CreditNoteReturnPeriod is { } returnPeriod
            ? new GstCreditNoteVoidFence(
                returnPeriod,
                row.CreditNoteDocument?.Buyer.IsRegistered == true ? BuyerScope.Registered : BuyerScope.Other)
            : null;
        return new SaleReturnVoidTarget(row.SaleId, noteMonthStart, creditNoteFence);
    }

    public async Task<SaleReturn?> GetCreditNoteAsync(
        Guid shopId,
        Guid saleReturnId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.ShopId == shopId && r.Id == saleReturnId, cancellationToken);

    public async Task<SaleReturn?> GetByIdWithItemsAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(r => r.Items)
            .Include(r => r.GstOutwardLines)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.ShopId == shopId && r.Id == saleReturnId, cancellationToken);

    public override void Update(SaleReturn entity)
    {
        if (Context.Entry(entity).State == EntityState.Detached)
        {
            DbSet.Update(entity);
            return;
        }

        foreach (var line in entity.GstOutwardLines)
        {
            var entry = Context.Entry(line);
            if (entry.State == EntityState.Detached)
            {
                entry.State = EntityState.Added;
            }
        }
    }

    public async Task<SaleReturn?> GetByReturnNumberAsync(
        Guid shopId,
        string returnNumber,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.ShopId == shopId && r.ReturnNumber == returnNumber, cancellationToken);

    public async Task<IReadOnlyList<SaleReturn>> GetByShopAndDateRangeAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default)
    {
        return await DbSet
            .Include(r => r.Items)
            .Where(r => r.ShopId == shopId
                && r.BusinessDate >= startDate
                && r.BusinessDate <= endDate)
            .OrderByDescending(r => r.ProcessedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SaleReturn>> GetPostedInRangeAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default)
    {
        // The two branches load items and settlements side by side in one PostgreSQL snapshot.
        // Each row carries at most one child, so result size grows with their sum.
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var branches = _context.Database.SqlQuery<bool>($"""SELECT * FROM (VALUES (true), (false)) AS branches("Value")""");
        var rows = await (
            from posted in DbSet
            where posted.ShopId == shopId
                && ((posted.BusinessDate >= startDate && posted.BusinessDate <= endDate)
                    || (posted.VoidedBusinessDate >= startDate && posted.VoidedBusinessDate <= endDate))
            from loadItems in branches
            from item in posted.Items.Where(_ => loadItems).DefaultIfEmpty()
            from settlement in posted.Settlements.Where(_ => !loadItems).DefaultIfEmpty()
            orderby posted.ProcessedAt, posted.Id
            select new { Return = posted, Item = item, Settlement = settlement })
            .AsNoTrackingWithIdentityResolution()
            .ToListAsync(cancellationToken);

        // EF's standalone identity map attaches both children to their return without tracking report data on the caller's context.
        return rows.Select(row => row.Return).DistinctBy(posted => posted.Id).ToList();
    }

    public async Task<IReadOnlyList<SaleReturn>> GetBySaleIdsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> saleIds,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .AsNoTracking()
            .Include(r => r.Items)
            .Where(r => r.ShopId == shopId && saleIds.Contains(r.SaleId))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SaleReturn>> GetBySaleAsync(Guid shopId, Guid saleId, CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(r => r.Items)
            .Where(r => r.ShopId == shopId && r.SaleId == saleId)
            .OrderByDescending(r => r.ProcessedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SaleReturnItem>> GetLinesBySaleItemAsync(
        Guid shopId,
        Guid saleItemId,
        CancellationToken cancellationToken = default) =>
        await _context.SaleReturnItems
            .Where(i => i.ShopId == shopId && i.SaleItemId == saleItemId)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(cancellationToken);
}
