using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class SupplierLedgerEntryConfiguration : IEntityTypeConfiguration<SupplierLedgerEntry>
{
    public void Configure(EntityTypeBuilder<SupplierLedgerEntry> builder)
    {
        builder.ToTable("supplier_ledger_entries", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("ck_supplier_ledger_entries_amount_non_zero", "amount <> 0");
            tableBuilder.HasCheckConstraint(
                "ck_supplier_ledger_entries_batch_by_type",
                """
                (entry_type IN ('GOODS_RECEIVED', 'COST_ADJUSTED', 'SUPPLIER_RETURN_CREDIT') AND batch_id IS NOT NULL)
                OR (entry_type IN ('PAYMENT_MADE', 'RECORD_ADJUSTED', 'BILL_RECORDED', 'BILL_VOIDED') AND batch_id IS NULL)
                OR entry_type = 'REVERSAL'
                """);
            tableBuilder.HasCheckConstraint(
                "ck_supplier_ledger_entries_bill",
                "(entry_type IN ('BILL_RECORDED', 'BILL_VOIDED')) = (supplier_bill_id IS NOT NULL)");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.ShopId)
            .IsRequired();

        builder.Property(e => e.SupplierId)
            .IsRequired();

        builder.Property(e => e.BatchId);

        builder.Property(e => e.EntryType)
            .HasConversion(e => ToProviderValue(e), value => FromProviderValue(value))
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(e => e.Amount)
            .HasPrecision(14, 2)
            .IsRequired();

        builder.Property(e => e.EntryDate)
            .IsRequired();

        builder.Property(e => e.Notes)
            .HasMaxLength(255);

        builder.Property(e => e.CreatedBy)
            .IsRequired();

        builder.HasIndex(e => new { e.ShopId, e.SupplierId, e.EntryDate });
        builder.HasIndex(e => new { e.ShopId, e.BatchId, e.EntryType });

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(e => e.ShopId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(e => e.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupplierBill>()
            .WithMany()
            .HasForeignKey(e => e.SupplierBillId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryBatch>()
            .WithMany()
            .HasForeignKey(e => e.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static string ToProviderValue(SupplierLedgerEntryType entryType)
    {
        return entryType switch
        {
            SupplierLedgerEntryType.GoodsReceived => "GOODS_RECEIVED",
            SupplierLedgerEntryType.PaymentMade => "PAYMENT_MADE",
            SupplierLedgerEntryType.RecordAdjusted => "RECORD_ADJUSTED",
            SupplierLedgerEntryType.Reversal => "REVERSAL",
            SupplierLedgerEntryType.CostAdjusted => "COST_ADJUSTED",
            SupplierLedgerEntryType.SupplierReturnCredit => "SUPPLIER_RETURN_CREDIT",
            SupplierLedgerEntryType.BillRecorded => "BILL_RECORDED",
            SupplierLedgerEntryType.BillVoided => "BILL_VOIDED",
            _ => throw new ArgumentOutOfRangeException(nameof(entryType), entryType, null)
        };
    }

    private static SupplierLedgerEntryType FromProviderValue(string value)
    {
        return value switch
        {
            "GOODS_RECEIVED" => SupplierLedgerEntryType.GoodsReceived,
            "PAYMENT_MADE" => SupplierLedgerEntryType.PaymentMade,
            "RECORD_ADJUSTED" => SupplierLedgerEntryType.RecordAdjusted,
            "REVERSAL" => SupplierLedgerEntryType.Reversal,
            "COST_ADJUSTED" => SupplierLedgerEntryType.CostAdjusted,
            "SUPPLIER_RETURN_CREDIT" => SupplierLedgerEntryType.SupplierReturnCredit,
            "BILL_RECORDED" => SupplierLedgerEntryType.BillRecorded,
            "BILL_VOIDED" => SupplierLedgerEntryType.BillVoided,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, null)
        };
    }
}
