using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ExpenseGstDetailConfiguration : IEntityTypeConfiguration<ExpenseGstDetail>
{
    public void Configure(EntityTypeBuilder<ExpenseGstDetail> builder)
    {
        builder.ToTable("expense_gst_details", ConfigureChecks);
        builder.HasKey(detail => detail.Id);
        builder.Property(detail => detail.Id).ValueGeneratedNever();

        builder.Property(detail => detail.SupplierName).HasMaxLength(SupplierGstProfile.LegalNameMaxLength).IsRequired();
        builder.Property(detail => detail.SupplierGstin).HasMaxLength(Gstin.Length);
        builder.Property(detail => detail.SupplierStateCode).HasMaxLength(2);
        builder.Property(detail => detail.BillNumber).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(detail => detail.BillNumberKey).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(detail => detail.ExternalSelfInvoiceNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(detail => detail.HsnSac).HasMaxLength(8).IsRequired();
        builder.Property(detail => detail.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(detail => detail.RecipientStateCode).HasMaxLength(2).IsRequired();
        builder.Property(detail => detail.PlaceOfSupplyStateCode).HasMaxLength(2).IsRequired();
        builder.Property(detail => detail.RatePercent).HasPrecision(5, 2);
        builder.Property(detail => detail.CessRatePercent).HasPrecision(5, 2);
        builder.Property(detail => detail.TaxableValue).HasPrecision(14, 2);
        builder.Property(detail => detail.Igst).HasPrecision(14, 2);
        builder.Property(detail => detail.Cgst).HasPrecision(14, 2);
        builder.Property(detail => detail.SgstUtgst).HasPrecision(14, 2);
        builder.Property(detail => detail.Cess).HasPrecision(14, 2);
        builder.Property(detail => detail.DocumentValue).HasPrecision(14, 2);

        builder.HasIndex(detail => detail.ExpenseId).IsUnique();
        builder.HasIndex(detail => new { detail.ShopId, detail.SupplierGstin, detail.FiscalYearStart, detail.BillNumberKey })
            .HasDatabaseName("ix_expense_gst_details_supplier_document");

        builder.HasOne<Expense>()
            .WithOne()
            .HasPrincipalKey<Expense>(expense => new { expense.Id, expense.ShopId })
            .HasForeignKey<ExpenseGstDetail>(detail => new { detail.ExpenseId, detail.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasPrincipalKey(supplier => new { supplier.Id, supplier.ShopId })
            .HasForeignKey(detail => new { detail.SupplierId, detail.ShopId })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureChecks(TableBuilder<ExpenseGstDetail> table)
    {
        table.HasCheckConstraint(
            "ck_expense_gst_details_enums",
            "recipient_tax_regime BETWEEN 0 AND 3 AND supplier_registration_type BETWEEN 1 AND 3 " +
            "AND supply_class BETWEEN 1 AND 4 AND itc_eligibility BETWEEN 1 AND 4 AND itc_nature BETWEEN 1 AND 3");
        table.HasCheckConstraint(
            "ck_expense_gst_details_amounts",
            "taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0 " +
            "AND rate_percent >= 0 AND cess_rate_percent >= 0 AND document_value > 0 " +
            "AND document_value = taxable_value + CASE WHEN reverse_charge THEN 0 ELSE igst + cgst + sgst_utgst + cess END");
        table.HasCheckConstraint(
            "ck_expense_gst_details_period",
            "bill_date <= booking_date AND return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
        table.HasCheckConstraint(
            "ck_expense_gst_details_external_self_invoice",
            "(reverse_charge OR num_nonnulls(external_self_invoice_number, external_self_invoice_date) = 0) " +
            "AND (external_self_invoice_date IS NULL OR external_self_invoice_date <= booking_date)");
    }
}
