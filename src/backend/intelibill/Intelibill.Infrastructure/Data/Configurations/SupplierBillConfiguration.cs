using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class SupplierBillConfiguration : IEntityTypeConfiguration<SupplierBill>
{
    public void Configure(EntityTypeBuilder<SupplierBill> builder)
    {
        builder.ToTable("supplier_bills", ConfigureChecks);
        builder.HasKey(bill => bill.Id);
        builder.Property(bill => bill.Id).ValueGeneratedNever();

        builder.Property(bill => bill.SupplierDocumentNumber).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(bill => bill.SupplierDocumentNumberKey).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(bill => bill.SupplierDocumentIdentity).HasMaxLength(SupplierDocumentNumber.MaxLength).IsRequired();
        builder.Property(bill => bill.OriginalDocumentNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(bill => bill.ExternalSelfInvoiceNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(bill => bill.SupplierLegalName).HasMaxLength(SupplierGstProfile.LegalNameMaxLength).IsRequired();
        builder.Property(bill => bill.SupplierGstin).HasMaxLength(Gstin.Length);
        builder.Property(bill => bill.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(bill => bill.SupplierStateCode).HasMaxLength(2);
        builder.Property(bill => bill.RecipientStateCode).HasMaxLength(2).IsRequired();
        builder.Property(bill => bill.PlaceOfSupplyStateCode).HasMaxLength(2).IsRequired();
        builder.Property(bill => bill.Notes).HasMaxLength(SupplierBill.MaxNotesLength);
        builder.Property(bill => bill.VoidReason).HasMaxLength(SupplierBill.MaxVoidReasonLength);

        builder.Property(bill => bill.TaxableTotal).HasPrecision(14, 2);
        builder.Property(bill => bill.IgstTotal).HasPrecision(14, 2);
        builder.Property(bill => bill.CgstTotal).HasPrecision(14, 2);
        builder.Property(bill => bill.SgstUtgstTotal).HasPrecision(14, 2);
        builder.Property(bill => bill.CessTotal).HasPrecision(14, 2);
        builder.Property(bill => bill.RoundOff).HasPrecision(4, 2);
        builder.Property(bill => bill.DocumentTotal).HasPrecision(14, 2);
        builder.Property(bill => bill.PayableAmount).HasPrecision(14, 2);

        ConfigureEnums(builder);
        ConfigureRelationships(builder);
        ConfigureIndexes(builder);
    }

    private static void ConfigureChecks(TableBuilder<SupplierBill> table)
    {
        table.HasCheckConstraint(
            "ck_supplier_bills_types",
            "document_type IN ('INVOICE', 'DEBIT_NOTE', 'CREDIT_NOTE') " +
            "AND source IN ('STANDALONE', 'RECEIPT_LOTS', 'SUPPLIER_RETURN_CREDIT') " +
            "AND payable_effect IN ('NOT_POSTED', 'POSTED', 'CARRIED_BY_RETURN_CREDIT') " +
            "AND supplier_registration_type IN ('REGULAR', 'COMPOSITION', 'UNREGISTERED') " +
            "AND recipient_tax_regime IN ('NOT_DECLARED', 'REGULAR', 'COMPOSITION', 'UNREGISTERED')");
        table.HasCheckConstraint(
            "ck_supplier_bills_amounts",
            "taxable_total >= 0 AND igst_total >= 0 AND cgst_total >= 0 AND sgst_utgst_total >= 0 AND cess_total >= 0 " +
            "AND round_off BETWEEN -1 AND 1 AND document_total >= 0 " +
            "AND document_total = taxable_total + round_off +" +
            " CASE WHEN reverse_charge THEN 0 ELSE igst_total + cgst_total + sgst_utgst_total + cess_total END " +
            "AND payable_amount = CASE WHEN document_type = 'CREDIT_NOTE' THEN -document_total ELSE document_total END");
        table.HasCheckConstraint(
            "ck_supplier_bills_void",
            "(status = 'RECORDED' AND num_nonnulls(voided_at, voided_by, void_reason) = 0) " +
            "OR (status = 'VOIDED' AND num_nonnulls(voided_at, voided_by, void_reason) = 3 AND length(void_reason) >= 3)");
        table.HasCheckConstraint(
            "ck_supplier_bills_original",
            "(original_bill_id IS NULL AND num_nonnulls(original_document_number, original_document_date) = 0) " +
            "OR (original_bill_id IS NOT NULL AND document_type <> 'INVOICE' " +
            "AND num_nonnulls(original_document_number, original_document_date) = 2)");
        table.HasCheckConstraint(
            "ck_supplier_bills_source",
            "(source <> 'RECEIPT_LOTS' OR document_type = 'INVOICE') " +
            "AND (source = 'SUPPLIER_RETURN_CREDIT') = (supplier_return_id IS NOT NULL) " +
            "AND (source <> 'SUPPLIER_RETURN_CREDIT' OR (document_type = 'CREDIT_NOTE' AND original_bill_id IS NOT NULL " +
            "AND payable_effect IN ('POSTED', 'CARRIED_BY_RETURN_CREDIT'))) " +
            "AND (payable_effect <> 'CARRIED_BY_RETURN_CREDIT' OR source = 'SUPPLIER_RETURN_CREDIT')");
        table.HasCheckConstraint(
            "ck_supplier_bills_document_period",
            "supplier_document_date <= booking_date AND return_period BETWEEN 201707 AND 999912 " +
            "AND return_period % 100 BETWEEN 1 AND 12");
        table.HasCheckConstraint(
            "ck_supplier_bills_external_self_invoice",
            "(reverse_charge OR num_nonnulls(external_self_invoice_number, external_self_invoice_date) = 0) " +
            "AND (external_self_invoice_date IS NULL OR external_self_invoice_date <= booking_date)");
    }

    private static void ConfigureEnums(EntityTypeBuilder<SupplierBill> builder)
    {
        builder.Property(bill => bill.DocumentType)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<SupplierBillDocumentType>(value))
            .HasMaxLength(16);
        builder.Property(bill => bill.Status)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<SupplierBillStatus>(value))
            .HasMaxLength(8);
        builder.Property(bill => bill.Source)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<SupplierBillSource>(value))
            .HasMaxLength(24);
        builder.Property(bill => bill.PayableEffect)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<SupplierBillPayableEffect>(value))
            .HasMaxLength(24);
        builder.Property(bill => bill.SupplierRegistrationType)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<SupplierRegistrationType>(value))
            .HasMaxLength(16);
        builder.Property(bill => bill.RecipientTaxRegime)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<TaxRegime>(value))
            .HasMaxLength(16);
    }

    private static void ConfigureRelationships(EntityTypeBuilder<SupplierBill> builder)
    {
        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(bill => bill.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasPrincipalKey(supplier => new { supplier.Id, supplier.ShopId })
            .HasForeignKey(bill => new { bill.SupplierId, bill.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupplierBill>()
            .WithMany()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(bill => new { bill.OriginalBillId, bill.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupplierReturn>()
            .WithMany()
            .HasPrincipalKey(supplierReturn => new { supplierReturn.Id, supplierReturn.ShopId })
            .HasForeignKey(bill => new { bill.SupplierReturnId, bill.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(bill => bill.Lines)
            .WithOne()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(line => new { line.SupplierBillId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(bill => bill.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigureIndexes(EntityTypeBuilder<SupplierBill> builder)
    {
        // The separator-stripped matching key is too loose for identity: distinct numbers such as 1/15 and 11/5 share it.
        builder.HasIndex(bill => new
        {
            bill.ShopId,
            bill.SupplierId,
            bill.FiscalYearStart,
            bill.DocumentType,
            bill.SupplierDocumentIdentity,
        })
            .HasDatabaseName(SupplierBillConstraints.DocumentUnique)
            .IsUnique()
            .HasFilter("status = 'RECORDED'");

        builder.HasIndex(bill => new { bill.SupplierReturnId, bill.OriginalBillId })
            .HasDatabaseName(SupplierBillConstraints.ReturnCreditUnique)
            .IsUnique()
            .HasFilter("supplier_return_id IS NOT NULL AND status = 'RECORDED'");

        builder.HasIndex(bill => new { bill.ShopId, bill.ReturnPeriod });
        builder.HasIndex(bill => new { bill.ShopId, bill.SupplierId, bill.BookingDate });
    }
}
