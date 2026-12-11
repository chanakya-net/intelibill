using Intelibill.Shared.Web.Persistence;
using System.Linq.Expressions;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed partial class Gstr2bRepository(ApplicationDbContext context, IGstFilingProfileReader filingProfiles)
    : IGstr2bRepository
{
    public async Task<Gstr2bImport?> GetCurrentForUpdateAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
        {
            return await ScopedImports(key).SingleOrDefaultAsync(import => import.IsCurrent, ct);
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Locking the current GSTR-2B import requires a transaction.");
        }

        var imports = await context.Gstr2bImports
            .Where(row => row.ShopId == key.ShopId
            && row.RecipientGstin == key.RecipientGstin
            && row.ReturnPeriodValue == key.ReturnPeriod.Value
            && row.IsCurrent)
            .ForUpdate()
            .ToListAsync(ct);

        return imports.SingleOrDefault();
    }

    public Task<Gstr2bImportHeader?> GetCurrentAsync(Gstr2bPeriodKey key, CancellationToken ct) =>
        ScopedImports(key).Where(import => import.IsCurrent).Select(ImportHeader).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<Gstr2bImportHeader>> ListVersionsAsync(Gstr2bPeriodKey key, int limit, CancellationToken ct) =>
        await ScopedImports(key).OrderByDescending(import => import.ImportVersion)
            .Take(limit).Select(ImportHeader).ToListAsync(ct);

    public void AddImport(Gstr2bImport import, IReadOnlyList<Gstr2bLine> lines)
    {
        context.Gstr2bImports.Add(import);
        context.Gstr2bLines.AddRange(lines);
    }

    public async Task<IReadOnlyList<Gstr2bLine>> ListLinesAsync(Gstr2bPeriodKey key, Guid importId, CancellationToken ct) =>
        await ScopedLines(key, importId).OrderBy(line => line.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<Gstr2bLine>> ListLinesByIdsAsync(
        Gstr2bPeriodKey key, Guid importId, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        ids.Count == 0 ? [] : await ScopedLines(key, importId).Where(line => ids.Contains(line.Id)).ToListAsync(ct);

    public async Task<IReadOnlyList<Gstr2bLine>> ListHistoricalLinesByIdsAsync(
        Gstr2bPeriodKey key, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        ids.Count == 0 ? [] : await ScopedLines(key).Where(line => ids.Contains(line.Id)).ToListAsync(ct);

    public async Task<IReadOnlyList<Gstr2bLine>> ListLinesByMatchKeyAsync(
        Gstr2bPeriodKey key, Guid importId, string matchKey, int limit, CancellationToken ct)
    {
        var activeMatches = ScopedMatches(key, importId).Where(match => match.MatchKey == matchKey);
        return await ScopedLines(key, importId)
            .Where(line => activeMatches.Any(match => match.Gstr2bLineId == line.Id))
            .OrderBy(line => line.Id)
            .Take(limit)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Gstr2bLine>> ListUnpairedLinesForSupplierAsync(
        Gstr2bPeriodKey key, Guid importId, string supplierGstin, Gstr2bDocumentKind kind, int limit, CancellationToken ct)
    {
        var unpaired = ScopedMatches(key, importId).Where(match => match.SupplierBillId == null);
        return await ScopedLines(key, importId)
            .Where(line => line.SupplierGstin == supplierGstin && line.DocumentKind == kind
                && unpaired.Any(match => match.Gstr2bLineId == line.Id))
            .OrderByDescending(line => line.DocumentDate).ThenBy(line => line.Id)
            .Take(limit).ToListAsync(ct);
    }

    public async Task ReplaceMatchesAsync(
        Gstr2bPeriodKey key, Guid importId, IReadOnlyList<Gstr2bMatch> matches, CancellationToken ct)
    {
        if (context.Database.IsNpgsql())
        {
            await ScopedMatches(key, importId).ExecuteDeleteAsync(ct);
        }
        else
        {
            var previous = await ScopedMatches(key, importId).AsTracking().ToListAsync(ct);
            context.Gstr2bMatches.RemoveRange(previous);
        }

        context.Gstr2bMatches.AddRange(matches);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<Gstr2bPage<Gstr2bMatch>> ListMatchesAsync(
        Gstr2bPeriodKey key,
        Guid importId,
        Gstr2bMatchOutcome? outcome,
        string? supplierGstin,
        int offset,
        int limit,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var query = ScopedMatches(key, importId);
        if (outcome.HasValue)
        {
            query = query.Where(match => match.Outcome == outcome.Value);
        }

        if (supplierGstin is not null)
        {
            var lines = ScopedLines(key, importId).Where(line => line.SupplierGstin == supplierGstin);
            var bills = ScopedBooks(key).Where(bill => bill.SupplierGstin == supplierGstin);
            query = query.Where(match => lines.Any(line => line.Id == match.Gstr2bLineId)
                || bills.Any(bill => bill.Id == match.SupplierBillId));
        }

        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(match => match.MatchKey).ThenBy(match => match.Id)
            .Skip(offset).Take(limit).ToListAsync(ct);
        return new(items, count);
    }

    public async Task<IReadOnlyList<Gstr2bMatch>> ListMatchesForSubjectsAsync(
        Gstr2bPeriodKey key, Guid importId, Guid? lineId, Guid? billId, CancellationToken ct) =>
        await ScopedMatches(key, importId).Where(match =>
            (lineId.HasValue && match.Gstr2bLineId == lineId) || (billId.HasValue && match.SupplierBillId == billId))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Gstr2bMatchCount>> GetMatchCountsAsync(
        Gstr2bPeriodKey key, Guid importId, CancellationToken ct) =>
        await ScopedMatches(key, importId).GroupBy(match => match.Outcome)
            .Select(group => new Gstr2bMatchCount(group.Key, group.Count())).ToListAsync(ct);

    private IQueryable<Gstr2bImport> ScopedImports(Gstr2bPeriodKey key) =>
        context.Gstr2bImports.Where(import => import.ShopId == key.ShopId
            && import.RecipientGstin == key.RecipientGstin && import.ReturnPeriodValue == key.ReturnPeriod.Value);

    private IQueryable<Gstr2bLine> ScopedLines(Gstr2bPeriodKey key, Guid importId) =>
        ScopedLines(key).Where(line => line.ImportId == importId);

    private IQueryable<Gstr2bLine> ScopedLines(Gstr2bPeriodKey key) =>
        context.Gstr2bLines.AsNoTracking().Where(line => line.ShopId == key.ShopId
            && line.RecipientGstin == key.RecipientGstin && line.ReturnPeriodValue == key.ReturnPeriod.Value);

    private IQueryable<Gstr2bMatch> ScopedMatches(Gstr2bPeriodKey key, Guid importId) =>
        context.Gstr2bMatches.AsNoTracking().Where(match => match.ImportId == importId
            && match.ShopId == key.ShopId && match.RecipientGstin == key.RecipientGstin
            && match.ReturnPeriodValue == key.ReturnPeriod.Value);

    private static readonly Expression<Func<Gstr2bImport, Gstr2bImportHeader>> ImportHeader = import => new(
        import.Id,
        import.ImportVersion,
        import.IsCurrent,
        import.SourceFormat,
        import.SchemaVersion,
        import.GeneratedOn,
        import.ContentSha256,
        import.DocumentCount,
        new Gstr2bAmounts(import.TotalTaxable, import.TotalIgst, import.TotalCgst, import.TotalSgst, import.TotalCess),
        import.ImportedBy,
        import.ImportedAt,
        import.LastMatchedAt,
        import.SupersededAt);
}
