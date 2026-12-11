using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed class SupplierLedgerEntry : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid SupplierId { get; private set; }
    public Guid? SupplierBillId { get; private set; }
    public Guid? BatchId { get; private set; }
    public SupplierLedgerEntryType EntryType { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }

    private SupplierLedgerEntry() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<SupplierLedgerEntry> Create(
        Guid shopId,
        Guid supplierId,
        Guid? batchId,
        SupplierLedgerEntryType entryType,
        decimal amount,
        DateOnly entryDate,
        string? notes,
        Guid createdBy)
#pragma warning restore IB1004
    {
        if (entryType is SupplierLedgerEntryType.BillRecorded or SupplierLedgerEntryType.BillVoided)
        {
            return Errors.SupplierLedgerEntry.BillRequired;
        }

        var validation = Validate(entryType, batchId, amount);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        var entry = new SupplierLedgerEntry
        {
            ShopId = shopId,
            SupplierId = supplierId,
            BatchId = batchId,
            EntryType = entryType,
            Amount = amount,
            EntryDate = entryDate,
            Notes = NormalizeOptional(notes),
            CreatedBy = createdBy,
        };

        return entry;
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<SupplierLedgerEntry> CreateForBill(
        Guid shopId,
        Guid supplierId,
        Guid billId,
        SupplierLedgerEntryType entryType,
        decimal amount,
        DateOnly entryDate,
        Guid actorId)
#pragma warning restore IB1004
    {
        if (billId == Guid.Empty || entryType is not (SupplierLedgerEntryType.BillRecorded or SupplierLedgerEntryType.BillVoided))
        {
            return Errors.SupplierLedgerEntry.BillRequired;
        }

        if (amount == 0m)
        {
            return Errors.SupplierLedgerEntry.AmountZero;
        }

        return new SupplierLedgerEntry
        {
            ShopId = shopId,
            SupplierId = supplierId,
            SupplierBillId = billId,
            EntryType = entryType,
            Amount = amount,
            EntryDate = entryDate,
            CreatedBy = actorId,
        };
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private static ErrorOr<Success> Validate(SupplierLedgerEntryType entryType, Guid? batchId, decimal amount)
    {
        if (entryType == SupplierLedgerEntryType.SupplierReturnCredit && amount >= 0)
        {
            return Errors.SupplierLedgerEntry.CreditSignInvalid;
        }

        if (amount == 0)
        {
            return Errors.SupplierLedgerEntry.AmountZero;
        }

        var receiptLinked = entryType is SupplierLedgerEntryType.GoodsReceived
            or SupplierLedgerEntryType.CostAdjusted
            or SupplierLedgerEntryType.SupplierReturnCredit;
        if (receiptLinked && batchId is null)
        {
            return Errors.SupplierLedgerEntry.BatchRequired;
        }

        if (entryType is (SupplierLedgerEntryType.PaymentMade or SupplierLedgerEntryType.RecordAdjusted) && batchId is not null)
        {
            return Errors.SupplierLedgerEntry.BatchNotAllowed;
        }

        return Result.Success;
    }

    public void ReassignSupplier(Guid supplierId)
    {
        SupplierId = supplierId;
    }
}
