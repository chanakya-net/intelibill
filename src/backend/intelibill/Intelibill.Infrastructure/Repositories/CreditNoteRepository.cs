using Intelibill.Shared.Web.Persistence;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class CreditNoteRepository(ApplicationDbContext context)
    : RepositoryBase<CreditNote>(context), ICreditNoteRepository
{
    private readonly ApplicationDbContext _context = context;
    public Task<CreditNote?> GetByCodeAsync(Guid shopId, string code, CancellationToken cancellationToken = default) =>
        FindByCodeAsync(shopId, code, includeRedemptions: false, cancellationToken);

    public Task<CreditNote?> GetByCodeWithRedemptionsAsync(Guid shopId, string code, CancellationToken cancellationToken = default) =>
        FindByCodeAsync(shopId, code, includeRedemptions: true, cancellationToken);

    public async Task<CreditNote?> GetByCodeForUpdateWithRedemptionsAsync(
        Guid shopId,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (!_context.Database.IsNpgsql())
        {
            return await GetByCodeWithRedemptionsAsync(shopId, code, cancellationToken);
        }

        var normalizedCode = NormalizeLookupCode(code);

        // Raw SQL reason: Only the credit-note header subquery is locked; locking the nullable redemption join changes lock behavior.
        return await DbSet
            .FromSqlRaw(
                """
                SELECT *
                FROM credit_notes
                WHERE shop_id = {0}
                    AND REPLACE(REPLACE(UPPER(code), '-', ''), ' ', '') = {1}
                FOR UPDATE
                """,
                shopId,
                normalizedCode)
            .Include(c => c.Redemptions)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private Task<CreditNote?> FindByCodeAsync(
        Guid shopId,
        string code,
        bool includeRedemptions,
        CancellationToken cancellationToken)
    {
        var normalizedCode = NormalizeLookupCode(code);

        IQueryable<CreditNote> query = DbSet;
        if (includeRedemptions)
        {
            query = query.Include(c => c.Redemptions);
        }

        return query.FirstOrDefaultAsync(
            c => c.ShopId == shopId &&
                 // The existing unique index is on the stored code value, so normalized lookups
                 // intentionally apply string functions here instead of using the raw index.
                 // Credit note volume is expected to stay low enough that this per-shop scan is acceptable.
                 c.Code.Replace("-", string.Empty).Replace(" ", string.Empty) == normalizedCode,
            cancellationToken);
    }

    private static string NormalizeLookupCode(string code) =>
        code.Trim().Replace(
            "-",
            string.Empty,
            StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    public async Task<IReadOnlyList<CreditNote>> GetByReturnIdAsync(
        Guid shopId,
        Guid saleReturnId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(c => c.ShopId == shopId && c.SaleReturnId == saleReturnId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CreditNote>> GetByReturnIdsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> saleReturnIds,
        CancellationToken cancellationToken = default)
    {
        if (saleReturnIds.Count == 0)
        {
            return [];
        }

        return await DbSet
            .Where(c => c.ShopId == shopId && saleReturnIds.Contains(c.SaleReturnId))
            .ToListAsync(cancellationToken);
    }

    public async Task<CreditNote?> GetByIdWithRedemptionsAsync(Guid shopId, Guid id, CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(c => c.Redemptions)
            .FirstOrDefaultAsync(c => c.ShopId == shopId && c.Id == id, cancellationToken);

    public async Task<CreditNote?> GetBySaleReturnIdWithRedemptionsAsync(
        Guid shopId,
        Guid saleReturnId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(c => c.Redemptions)
            .FirstOrDefaultAsync(c => c.ShopId == shopId && c.SaleReturnId == saleReturnId, cancellationToken);

    public async Task<CreditNote?> GetBySaleReturnIdForUpdateWithRedemptionsAsync(
        Guid shopId,
        Guid saleReturnId,
        CancellationToken cancellationToken = default)
    {
        var wasTracked = _context.ChangeTracker.Entries<CreditNote>()
            .Any(e => e.Entity.ShopId == shopId && e.Entity.SaleReturnId == saleReturnId);

        if (_context.Database.IsNpgsql())
        {
            // Locked on its own, then read by a separate statement: a locking read that waited sees
            // the locked row as the holder left it, but anything it joined would be read as of the
            // moment it began — before the holder's redemptions were committed.
            _ = await _context
                .Set<Intelibill.Domain.Entities.CreditNote>()
                .Where(row => row.ShopId == shopId
                && row.SaleReturnId == saleReturnId)
                .OrderBy(row => row.Id)
                .ForUpdate()
                .Select(row => row.Id)
                .ToListAsync(cancellationToken);
        }

        var creditNote = await GetBySaleReturnIdWithRedemptionsAsync(shopId, saleReturnId, cancellationToken);
        if (creditNote is not null && wasTracked)
        {
            // EF hands back the instance it already tracked, with what it held before the lock.
            await _context.Entry(creditNote).ReloadAsync(cancellationToken);
            await _context.Entry(creditNote).Collection(c => c.Redemptions).LoadAsync(cancellationToken);
        }

        return creditNote;
    }

    public async Task AddRedemptionAsync(CreditNoteRedemption redemption, CancellationToken cancellationToken = default) =>
        await _context.CreditNoteRedemptions.AddAsync(redemption, cancellationToken);

    public async Task<IReadOnlyList<CreditNoteRedemptionListRow>> GetRedemptionsBySaleIdAsync(
        Guid shopId,
        Guid saleId,
        CancellationToken cancellationToken = default) =>
        await (from redemption in _context.CreditNoteRedemptions.AsNoTracking()
               join note in _context.CreditNotes.AsNoTracking() on redemption.CreditNoteId equals note.Id
               where redemption.ShopId == shopId && redemption.SaleId == saleId
               orderby redemption.CreatedAt, redemption.Id
               select new CreditNoteRedemptionListRow(
                   redemption.CreditNoteId,
                   note.Code,
                   redemption.Amount)).ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<CreditNoteListRow> Items, int TotalCount)> GetPagedAsync(
        Guid shopId,
        string? searchTerm,
        CreditNoteStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        var query = from cn in _context.CreditNotes.AsNoTracking()
                    join sr in _context.SaleReturns.AsNoTracking() on cn.SaleReturnId equals sr.Id
                    join s in _context.Sales.AsNoTracking() on sr.SaleId equals s.Id
                    where cn.ShopId == shopId
                    select new CreditNoteSearchProjection { Note = cn, SaleReturn = sr, Sale = s };

        query = ApplySearchFilter(query, searchTerm);
        query = ApplyStatusFilter(query, status, now);

        var totalCount = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(x => x.Note.CreatedAt)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new CreditNoteListRow(
                x.Note.Id,
                x.Note.Code,
                x.Note.OriginalAmount,
                x.Note.AvailableBalance,
                x.Note.ExpiresAt,
                x.Note.IsVoided,
                x.Note.CreatedAt,
                x.SaleReturn.Id,
                x.SaleReturn.ReturnNumber,
                x.Sale.Id,
                x.Sale.InvoiceNumber,
                x.Sale.CustomerName))
            .ToListAsync(cancellationToken);

        return (rows, totalCount);
    }

    private IQueryable<CreditNoteSearchProjection> ApplySearchFilter(
        IQueryable<CreditNoteSearchProjection> query,
        string? searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return query;
        }

        var trimmed = searchTerm.Trim();
        if (_context.Database.IsNpgsql())
        {
            var pattern = PartyDirectorySearch.Pattern(trimmed);
            return query.Where(x =>
                EF.Functions.ILike(x.Note.Code, pattern, "\\")
                || EF.Functions.ILike(x.SaleReturn.ReturnNumber, pattern, "\\")
                || EF.Functions.ILike(x.Sale.InvoiceNumber, pattern, "\\")
                || (x.Sale.CustomerName != null && EF.Functions.ILike(x.Sale.CustomerName, pattern, "\\")));
        }

        var lowerPattern = PartyDirectorySearch.Pattern(trimmed.ToLowerInvariant());
        return query.Where(x =>
            EF.Functions.Like(x.Note.Code.ToLowerInvariant(), lowerPattern, "\\")
            || EF.Functions.Like(x.SaleReturn.ReturnNumber.ToLowerInvariant(), lowerPattern, "\\")
            || EF.Functions.Like(x.Sale.InvoiceNumber.ToLowerInvariant(), lowerPattern, "\\")
            || (x.Sale.CustomerName != null && EF.Functions.Like(x.Sale.CustomerName.ToLowerInvariant(), lowerPattern, "\\")));
    }

    private static IQueryable<CreditNoteSearchProjection> ApplyStatusFilter(
        IQueryable<CreditNoteSearchProjection> query,
        CreditNoteStatus? status,
        DateTimeOffset now) =>
        status switch
        {
            CreditNoteStatus.Active => query.Where(x =>
                !x.Note.IsVoided && x.Note.AvailableBalance > 0
                && (!x.Note.ExpiresAt.HasValue || x.Note.ExpiresAt >= now)),
            CreditNoteStatus.Voided => query.Where(x => x.Note.IsVoided),
            CreditNoteStatus.FullyRedeemed => query.Where(x =>
                !x.Note.IsVoided && x.Note.AvailableBalance == 0m),
            CreditNoteStatus.Expired => query.Where(x =>
                !x.Note.IsVoided && x.Note.AvailableBalance > 0
                && x.Note.ExpiresAt.HasValue && x.Note.ExpiresAt < now),
            _ => query,
        };

    private sealed class CreditNoteSearchProjection
    {
        public required CreditNote Note { get; init; }
        public required SaleReturn SaleReturn { get; init; }
        public required Sale Sale { get; init; }
    }
}
