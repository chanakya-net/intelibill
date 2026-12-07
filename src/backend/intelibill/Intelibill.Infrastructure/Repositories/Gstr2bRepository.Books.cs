using System.Linq.Expressions;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.GstReturns;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed partial class Gstr2bRepository
{
    public Task<bool> HasBookChangesAsync(Gstr2bPeriodKey key, DateTimeOffset since, CancellationToken ct) =>
        ScopedBooks(key).AnyAsync(bill => bill.CreatedAt > since || bill.VoidedAt > since, ct);

    public async Task<IReadOnlyList<Gstr2bBookCandidate>> ListBookCandidatesAsync(
        Gstr2bPeriodKey key, int limit, CancellationToken ct)
    {
        var books = await EligibleBooksAsync(key, ct);
        return await books.OrderBy(bill => bill.SupplierDocumentDate).ThenBy(bill => bill.Id)
            .Take(limit).Select(BookCandidate).ToListAsync(ct);
    }

    public async Task<Gstr2bBookCandidate?> GetBookAsync(Gstr2bPeriodKey key, Guid billId, CancellationToken ct)
    {
        var books = await EligibleBooksAsync(key, ct);
        return await books.Where(bill => bill.Id == billId).Select(BookCandidate).SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<Gstr2bBookCandidate>> ListBooksByIdsAsync(
        Gstr2bPeriodKey key, IReadOnlyCollection<Guid> billIds, CancellationToken ct) =>
        billIds.Count == 0
            ? []
            : await ScopedBooks(key).Where(bill => billIds.Contains(bill.Id)).Select(BookCandidate).ToListAsync(ct);

    private async Task<IQueryable<SupplierBill>> EligibleBooksAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        var filingPeriodStart = await Gstr2bClaimQuery.GetFilingPeriodStartAsync(filingProfiles, key, ct);
        var quarterEnd = Gstr2bClaimQuery.UsesCombinedQuarterStatement(key, filingPeriodStart);
        var earlierBillIds = Gstr2bClaimQuery.EarlierClaimedBillIds(
            context, key, filingPeriodStart, includeCurrentPeriod: !quarterEnd, forMatching: true);
        var claimedBillIds = await Gstr2bClaimQuery.ClaimedInEarlierReturnsAsync(context, key, filingPeriodStart, ct);
        var amendedRefs = await Gstr2bClaimQuery.AmendedDocumentRefsAsync(context, key, ct);
        return ScopedBooks(key).Where(bill => bill.Status == SupplierBillStatus.Recorded
            && !earlierBillIds.Contains(bill.Id)
            && (!claimedBillIds.Contains(bill.Id)
                || amendedRefs.Contains(bill.SupplierGstin + "|" + bill.SupplierDocumentNumberKey)));
    }

    private IQueryable<SupplierBill> ScopedBooks(Gstr2bPeriodKey key)
    {
        var lastDay = key.ReturnPeriod.LastDay;
        return context.SupplierBills.AsNoTracking().Where(bill => bill.ShopId == key.ShopId
            && bill.RecipientGstin == key.RecipientGstin
            && bill.SupplierGstin != null
            && bill.SupplierRegistrationType == SupplierRegistrationType.Regular
            && bill.RecipientTaxRegime == TaxRegime.Regular
            && bill.SupplierDocumentDate <= lastDay
            && bill.BookingDate <= lastDay
            && bill.ReturnPeriod <= key.ReturnPeriod.Value);
    }

    private static readonly Expression<Func<SupplierBill, Gstr2bBookCandidate>> BookCandidate = bill => new(
        bill.Id,
        bill.SupplierGstin!,
        bill.SupplierLegalName,
        bill.DocumentType == SupplierBillDocumentType.CreditNote
            ? Gstr2bDocumentKind.CreditNote
            : bill.DocumentType == SupplierBillDocumentType.DebitNote ? Gstr2bDocumentKind.DebitNote : Gstr2bDocumentKind.Invoice,
        bill.SupplierDocumentNumber,
        bill.SupplierDocumentDate,
        bill.BookingDate,
        bill.CreatedAt,
        bill.DocumentTotal,
        bill.PlaceOfSupplyStateCode,
        bill.ReverseCharge,
        new Gstr2bAmounts(bill.TaxableTotal, bill.IgstTotal, bill.CgstTotal, bill.SgstUtgstTotal, bill.CessTotal));
}
