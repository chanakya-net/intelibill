using Intelibill.Application.Common.Gst;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class SupplierGstDocumentGuard(ApplicationDbContext db) : ISupplierGstDocumentGuard
{
    private const long SupplierGstDocumentLockSeed = 84_615_329;

    public async Task<bool> LockAndCheckExpenseForBillAsync(
        Guid shopId,
        string? supplierGstin,
        DateOnly fiscalYearStart,
        string documentNumberKey,
        SupplierBillDocumentType documentType,
        CancellationToken ct)
    {
        if (supplierGstin is null)
        {
            return false;
        }

        await LockAsync(shopId, supplierGstin, fiscalYearStart, documentNumberKey, ct);

        return documentType is SupplierBillDocumentType.Invoice
            && await HasExpenseAsync(shopId, supplierGstin, fiscalYearStart, documentNumberKey, replacedExpenseId: null, ct);
    }

    public async Task<bool> LockAndCheckExpenseAsync(
        Guid shopId,
        string? supplierGstin,
        DateOnly fiscalYearStart,
        string documentNumberKey,
        Guid? replacedExpenseId,
        CancellationToken ct)
    {
        if (supplierGstin is null)
        {
            return false;
        }

        await LockAsync(shopId, supplierGstin, fiscalYearStart, documentNumberKey, ct);

        return await HasInvoiceBillAsync(shopId, supplierGstin, fiscalYearStart, documentNumberKey, ct)
            || await HasExpenseAsync(shopId, supplierGstin, fiscalYearStart, documentNumberKey, replacedExpenseId, ct);
    }

    private async Task LockAsync(
        Guid shopId,
        string gstin,
        DateOnly fiscalYearStart,
        string numberKey,
        CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
        {
            return;
        }

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A GST supplier document lock requires a transaction.");
        }

        var key = FormattableString.Invariant($"{shopId:D}/{gstin}/{fiscalYearStart:yyyy-MM-dd}/{numberKey}");
        var previous = await db.ReadLockTimeoutAsync(ct);
        await db.SetLockTimeoutAsync(LockWait.Standard, ct);
        // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
        await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, {SupplierGstDocumentLockSeed}))",
                ct);
        await db.SetLocalConfigAsync("lock_timeout", previous, ct);
    }

    private Task<bool> HasInvoiceBillAsync(Guid shopId, string gstin, DateOnly fiscalYearStart, string numberKey, CancellationToken ct) =>
        db.SupplierBills.AnyAsync(bill =>
            bill.ShopId == shopId && bill.SupplierGstin == gstin && bill.FiscalYearStart == fiscalYearStart
            && bill.SupplierDocumentNumberKey == numberKey && bill.Status == SupplierBillStatus.Recorded
            && bill.DocumentType == SupplierBillDocumentType.Invoice, ct);

    private Task<bool> HasExpenseAsync(
        Guid shopId,
        string gstin,
        DateOnly fiscalYearStart,
        string numberKey,
        Guid? replacedExpenseId,
        CancellationToken ct) =>
        (from detail in db.ExpenseGstDetails
         join expense in db.Expenses on detail.ExpenseId equals expense.Id
         where detail.ShopId == shopId && expense.ShopId == shopId && !expense.IsVoided
             && (replacedExpenseId == null || expense.Id != replacedExpenseId)
             && detail.SupplierGstin == gstin && detail.FiscalYearStart == fiscalYearStart && detail.BillNumberKey == numberKey
         select expense.Id).AnyAsync(ct);
}
