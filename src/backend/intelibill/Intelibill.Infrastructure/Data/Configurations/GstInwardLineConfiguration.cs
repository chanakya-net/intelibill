using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstInwardLineConfiguration : IEntityTypeConfiguration<GstInwardLine>
{
    public void Configure(EntityTypeBuilder<GstInwardLine> builder)
    {
        builder.ToTable("gst_inward_lines", ConfigureChecks);
        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();

        builder.Property(line => line.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(line => line.RecipientStateCode).HasMaxLength(2).IsRequired();
        builder.Property(line => line.SupplierGstin).HasMaxLength(Gstin.Length);
        builder.Property(line => line.SupplierLegalName).HasMaxLength(SupplierGstProfile.LegalNameMaxLength).IsRequired();
        builder.Property(line => line.SupplierStateCode).HasMaxLength(2);
        builder.Property(line => line.DocNumber).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(line => line.DocNumberKey).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(line => line.OriginalDocNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(line => line.ExternalSelfInvoiceNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(line => line.PlaceOfSupply).HasMaxLength(2).IsRequired();
        builder.Property(line => line.ImportType).HasMaxLength(8).HasDefaultValue("NONE").IsRequired();
        builder.Property(line => line.HsnSac).HasMaxLength(8);
        builder.Property(line => line.Uqc).HasMaxLength(10);
        builder.Property(line => line.Quantity).HasPrecision(18, 3);
        builder.Property(line => line.RatePercent).HasPrecision(5, 2);
        builder.Property(line => line.CessRatePercent).HasPrecision(5, 2);
        builder.Property(line => line.TaxableValue).HasPrecision(18, 2);
        builder.Property(line => line.Igst).HasPrecision(18, 2);
        builder.Property(line => line.Cgst).HasPrecision(18, 2);
        builder.Property(line => line.SgstUtgst).HasPrecision(18, 2);
        builder.Property(line => line.Cess).HasPrecision(18, 2);
        builder.Property(line => line.DocumentValue).HasPrecision(18, 2);
        builder.Property(line => line.ItcIgst).HasPrecision(18, 2);
        builder.Property(line => line.ItcCgst).HasPrecision(18, 2);
        builder.Property(line => line.ItcSgstUtgst).HasPrecision(18, 2);
        builder.Property(line => line.ItcCess).HasPrecision(18, 2);

        ConfigureIndexes(builder);
        ConfigureRelationships(builder);
    }

    private static void ConfigureChecks(TableBuilder<GstInwardLine> table)
    {
        table.HasCheckConstraint(
            "ck_gst_inward_lines_enums",
            "doc_kind BETWEEN 1 AND 3 AND entry_kind IN (1, 2) AND supply_class BETWEEN 1 AND 4 " +
            "AND supplier_reg_type BETWEEN 1 AND 3 AND recipient_tax_regime BETWEEN 0 AND 3 AND import_type = 'NONE' " +
            "AND itc_eligibility BETWEEN 1 AND 4 AND itc_nature BETWEEN 1 AND 3");
        table.HasCheckConstraint(
            "ck_gst_inward_lines_source",
            "(doc_source = 1 AND supplier_bill_id IS NOT NULL AND supplier_bill_line_id IS NOT NULL AND expense_id IS NULL " +
            "AND supplier_id IS NOT NULL AND quantity IS NOT NULL AND uqc IS NOT NULL) " +
            "OR (doc_source = 2 AND supplier_bill_id IS NULL AND supplier_bill_line_id IS NULL AND expense_id IS NOT NULL " +
            "AND doc_kind = 1 AND quantity IS NULL AND uqc IS NULL)");
        table.HasCheckConstraint("ck_gst_inward_lines_reversal", "(entry_kind = 2) = (reverses_line_id IS NOT NULL)");
        table.HasCheckConstraint(
            "ck_gst_inward_lines_sign",
            "(((doc_kind = 3) <> (entry_kind = 2)) AND COALESCE(quantity, 0) <= 0 AND taxable_value <= 0 " +
            "AND igst <= 0 AND cgst <= 0 AND sgst_utgst <= 0 AND cess <= 0 AND document_value <= 0) " +
            "OR (((doc_kind = 3) = (entry_kind = 2)) AND COALESCE(quantity, 0) >= 0 AND taxable_value >= 0 " +
            "AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0 AND document_value >= 0)");
        table.HasCheckConstraint(
            "ck_gst_inward_lines_tax",
            "(is_interstate AND cgst = 0 AND sgst_utgst = 0 AND NOT is_utgst OR NOT is_interstate AND igst = 0) " +
            "AND (supply_class = 1 OR " +
            "(rate_percent = 0 AND cess_rate_percent = 0 AND igst = 0 AND cgst = 0 AND sgst_utgst = 0 AND cess = 0)) " +
            "AND rate_percent >= 0 AND cess_rate_percent >= 0");
        table.HasCheckConstraint(
            "ck_gst_inward_lines_itc",
            "(itc_eligibility = 1 AND itc_igst = igst AND itc_cgst = cgst AND itc_sgst_utgst = sgst_utgst AND itc_cess = cess) " +
            "OR (itc_eligibility <> 1 AND itc_igst = 0 AND itc_cgst = 0 AND itc_sgst_utgst = 0 AND itc_cess = 0)");
        table.HasCheckConstraint(
            "ck_gst_inward_lines_month",
            "return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
        table.HasCheckConstraint(
            "ck_gst_inward_lines_external_self_invoice",
            "reverse_charge OR num_nonnulls(external_self_invoice_number, external_self_invoice_date) = 0");
    }

    private static void ConfigureIndexes(EntityTypeBuilder<GstInwardLine> builder)
    {
        builder.HasIndex(line => new { line.ShopId, line.ReturnPeriod });
        builder.HasIndex(line => new { line.ShopId, line.SupplierGstin, line.FiscalYearStart, line.DocNumberKey })
            .HasDatabaseName("ix_gst_inward_lines_supplier_document");
        builder.HasIndex(line => new { line.SupplierBillLineId, line.EntryKind })
            .HasDatabaseName("ux_gst_inward_lines_bill_line_entry")
            .IsUnique()
            .HasFilter("supplier_bill_line_id IS NOT NULL");
        builder.HasIndex(line => new { line.ExpenseId, line.EntryKind })
            .HasDatabaseName("ux_gst_inward_lines_expense_entry")
            .IsUnique()
            .HasFilter("expense_id IS NOT NULL");
        builder.HasIndex(line => line.ReversesLineId)
            .HasDatabaseName("ux_gst_inward_lines_reverses_line_id")
            .IsUnique()
            .HasFilter("reverses_line_id IS NOT NULL");
    }

    private static void ConfigureRelationships(EntityTypeBuilder<GstInwardLine> builder)
    {
        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(line => line.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupplierBill>()
            .WithMany()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(line => new { line.SupplierBillId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupplierBillLine>()
            .WithMany()
            .HasPrincipalKey(line => new { line.Id, line.SupplierBillId, line.ShopId })
            .HasForeignKey(line => new { line.SupplierBillLineId, line.SupplierBillId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Expense>()
            .WithMany()
            .HasPrincipalKey(expense => new { expense.Id, expense.ShopId })
            .HasForeignKey(line => new { line.ExpenseId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<GstInwardLine>()
            .WithMany()
            .HasPrincipalKey(line => new { line.Id, line.ShopId })
            .HasForeignKey(line => new { line.ReversesLineId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
