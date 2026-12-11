using Intelibill.Shared.Web.Persistence;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed partial class Gstr2bRepository
{
    public async Task<IReadOnlyList<Gstr2bMatchCase>> ListCasesForUpdateAsync(
        Gstr2bPeriodKey key, int limit, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
        {
            return await ScopedCases(key).OrderBy(item => item.Id).Take(limit).ToListAsync(ct);
        }

        RequireCaseTransaction();
        return await context.Gstr2bMatchCases
            .Where(row => row.ShopId == key.ShopId
            && row.RecipientGstin == key.RecipientGstin
            && row.ReturnPeriodValue == key.ReturnPeriod.Value)
            .OrderBy(row => row.Id)
            .Take(limit)
            .ForUpdate()
            .ToListAsync(ct);
    }

    public async Task<Gstr2bPeriodKey?> GetCasePeriodAsync(Guid shopId, string recipientGstin, Guid caseId, CancellationToken ct)
    {
        var month = await context.Gstr2bMatchCases.AsNoTracking()
            .Where(item => item.Id == caseId && item.ShopId == shopId && item.RecipientGstin == recipientGstin)
            .Select(item => (int?)item.ReturnPeriodValue).SingleOrDefaultAsync(ct);
        return month is { } found ? new(shopId, recipientGstin, new GstReturnMonth(found)) : null;
    }

    public async Task<Gstr2bMatchCase?> GetCaseForUpdateAsync(Gstr2bPeriodKey key, Guid caseId, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
        {
            return await ScopedCases(key).SingleOrDefaultAsync(item => item.Id == caseId, ct);
        }

        RequireCaseTransaction();
        var rows = await context.Gstr2bMatchCases
            .Where(row => row.Id == caseId
            && row.ShopId == key.ShopId
            && row.RecipientGstin == key.RecipientGstin
            && row.ReturnPeriodValue == key.ReturnPeriod.Value)
            .ForUpdate()
            .ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    public Task<Gstr2bMatchCase?> GetCaseAsync(Gstr2bPeriodKey key, Guid caseId, CancellationToken ct) =>
        ScopedCases(key).AsNoTracking().SingleOrDefaultAsync(item => item.Id == caseId, ct);

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<Gstr2bPage<Gstr2bMatchCase>> ListCasesAsync(
        Gstr2bPeriodKey key,
        Gstr2bCaseStatus? status,
        Gstr2bMatchOutcome? outcome,
        string? supplierGstin,
        int offset,
        int limit,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var query = ScopedCases(key).AsNoTracking();
        if (status.HasValue)
        {
            query = query.Where(item => item.Status == status.Value);
        }

        if (status is not Gstr2bCaseStatus.Resolved)
        {
            query = query.Where(item => item.IsCurrent);
        }

        if (outcome.HasValue)
        {
            query = query.Where(item => item.CurrentOutcome == outcome.Value);
        }

        if (supplierGstin is not null)
        {
            query = query.Where(item => item.SupplierGstin == supplierGstin);
        }

        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(item => item.IsCurrent).ThenBy(item => item.Status)
            .ThenBy(item => item.MatchKey).ThenBy(item => item.Id).Skip(offset).Take(limit).ToListAsync(ct);
        return new(items, count);
    }

    public async Task<IReadOnlyList<Gstr2bMatchCase>> ListCasesForReviewAsync(
        Gstr2bPeriodKey key, Gstr2bReviewSubjects subjects, CancellationToken ct) =>
        await ScopedCases(key).AsNoTracking().Where(item =>
            subjects.MatchKeys.Contains(item.MatchKey)
            || item.Status == Gstr2bCaseStatus.Resolved
                && (item.Resolution == Gstr2bCaseAction.MarkIneligible || item.Resolution == Gstr2bCaseAction.Defer)
                && (item.Gstr2bLineId.HasValue && subjects.LineIds.Contains(item.Gstr2bLineId.Value)
                    || item.SupplierBillId.HasValue && subjects.BillIds.Contains(item.SupplierBillId.Value)))
            .ToListAsync(ct);

    public Task<int> CountOpenCasesAsync(Gstr2bPeriodKey key, CancellationToken ct) =>
        ScopedCases(key).CountAsync(item => item.IsCurrent && item.Status == Gstr2bCaseStatus.Open, ct);

    public async Task<IReadOnlyList<Gstr2bMatchCaseEvent>> ListCaseEventsAsync(
        Gstr2bPeriodKey key, Guid caseId, int limit, CancellationToken ct) =>
        await context.Gstr2bMatchCaseEvents.AsNoTracking().Where(item => item.CaseId == caseId
            && item.ShopId == key.ShopId && item.RecipientGstin == key.RecipientGstin && item.ReturnPeriodValue == key.ReturnPeriod.Value)
            .OrderByDescending(item => item.OccurredAt).ThenByDescending(item => item.Id).Take(limit).ToListAsync(ct);

    public async Task<IReadOnlyList<Gstr2bReviewedSelection>> ListConfirmedSelectionsAsync(
        Gstr2bPeriodKey key, IReadOnlyCollection<Guid> caseIds, CancellationToken ct)
    {
        if (caseIds.Count == 0)
        {
            return [];
        }

        var audit = context.Gstr2bMatchCaseEvents.AsNoTracking().Where(entry =>
            entry.ShopId == key.ShopId && entry.RecipientGstin == key.RecipientGstin && entry.ReturnPeriodValue == key.ReturnPeriod.Value
            && entry.LinkedGstr2bLineId.HasValue);
        var cases = ScopedCases(key).AsNoTracking().Where(item => caseIds.Contains(item.Id));
        return await (from item in cases
                      join entry in audit on item.Id equals entry.CaseId
                      where entry.Action == item.Resolution && entry.OccurredAt == item.ResolvedAt
                          && entry.LinkedSupplierBillId == item.LinkedSupplierBillId
                      select new Gstr2bReviewedSelection(item.Id, entry.LinkedGstr2bLineId!.Value))
            .Distinct().ToListAsync(ct);
    }

    public void AddCase(Gstr2bMatchCase matchCase) => context.Gstr2bMatchCases.Add(matchCase);

    public void AddCaseEvent(Gstr2bMatchCaseEvent caseEvent) => context.Gstr2bMatchCaseEvents.Add(caseEvent);

    private IQueryable<Gstr2bMatchCase> ScopedCases(Gstr2bPeriodKey key) =>
        context.Gstr2bMatchCases.Where(item => item.ShopId == key.ShopId
            && item.RecipientGstin == key.RecipientGstin && item.ReturnPeriodValue == key.ReturnPeriod.Value);

    private void RequireCaseTransaction()
    {
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Locking GSTR-2B cases requires a transaction.");
        }
    }
}
