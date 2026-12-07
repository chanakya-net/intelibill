using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class SupplierBillLineConfiguration : IEntityTypeConfiguration<SupplierBillLine>
{
    public void Configure(EntityTypeBuilder<SupplierBillLine> builder)
    {
        builder.ToTable("supplier_bill_lines", ConfigureChecks);
        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();

        builder.Property(line => line.Description).HasMaxLength(SupplierBillLine.MaxDescriptionLength).IsRequired();
        builder.Property(line => line.HsnSac).HasMaxLength(8).IsRequired();
        builder.Property(line => line.Uqc).HasMaxLength(8).IsRequired();
        builder.Property(line => line.Quantity).HasPrecision(14, 3);
        builder.Property(line => line.RatePercent).HasPrecision(5, 2);
        builder.Property(line => line.CessRatePercent).HasPrecision(5, 2);
        builder.Property(line => line.TaxableValue).HasPrecision(14, 2);
        builder.Property(line => line.Igst).HasPrecision(14, 2);
        builder.Property(line => line.Cgst).HasPrecision(14, 2);
        builder.Property(line => line.SgstUtgst).HasPrecision(14, 2);
        builder.Property(line => line.Cess).HasPrecision(14, 2);
        builder.Property(line => line.LineTotal).HasPrecision(14, 2);
        builder.Property(line => line.ItcIgst).HasPrecision(14, 2);
        builder.Property(line => line.ItcCgst).HasPrecision(14, 2);
        builder.Property(line => line.ItcSgstUtgst).HasPrecision(14, 2);
        builder.Property(line => line.ItcCess).HasPrecision(14, 2);

        ConfigureEnums(builder);
        ConfigureRelationships(builder);

        builder.HasIndex(line => new { line.SupplierBillId, line.LineNumber }).IsUnique();
    }

    private static void ConfigureChecks(TableBuilder<SupplierBillLine> table)
    {
        table.HasCheckConstraint(
            "ck_supplier_bill_lines_enums",
            "supply_class IN ('TAXABLE', 'NIL_RATED', 'EXEMPT', 'NON_GST') " +
            "AND itc_eligibility IN ('ELIGIBLE', 'INELIGIBLE_17_5', 'REVERSAL_RULE_42_43', 'INELIGIBLE_OTHER') " +
            "AND itc_nature IN ('INPUTS', 'INPUT_SERVICES', 'CAPITAL_GOODS')");
        table.HasCheckConstraint(
            "ck_supplier_bill_lines_amounts",
            "line_number BETWEEN 1 AND 200 AND quantity > 0 " +
            "AND rate_percent >= 0 AND cess_rate_percent >= 0 " +
            "AND taxable_value >= 0 AND line_total >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0");
        table.HasCheckConstraint(
            "ck_supplier_bill_lines_item_or_service",
            "num_nonnulls(item_id, service_id) <= 1 AND (receipt_value_id IS NULL OR service_id IS NULL)");
        table.HasCheckConstraint(
            "ck_supplier_bill_lines_itc",
            "(itc_eligibility = 'ELIGIBLE' AND itc_igst = igst AND itc_cgst = cgst AND itc_sgst_utgst = sgst_utgst AND itc_cess = cess) " +
            "OR (itc_eligibility <> 'ELIGIBLE' AND itc_igst = 0 AND itc_cgst = 0 AND itc_sgst_utgst = 0 AND itc_cess = 0)");
    }

    private static void ConfigureEnums(EntityTypeBuilder<SupplierBillLine> builder)
    {
        builder.Property(line => line.SupplyClass)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<GstSupplyClass>(value))
            .HasMaxLength(16);
        builder.Property(line => line.ItcEligibility)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<ItcEligibility>(value))
            .HasMaxLength(24);
        builder.Property(line => line.ItcNature)
            .HasConversion(
                value => SupplierBillEnumText.ToColumn(value),
                value => SupplierBillEnumText.FromColumn<ItcNature>(value))
            .HasMaxLength(16);
    }

    private static void ConfigureRelationships(EntityTypeBuilder<SupplierBillLine> builder)
    {
        builder.HasOne<PurchaseReceiptValue>()
            .WithMany()
            .HasPrincipalKey(receipt => new { receipt.Id, receipt.ShopId })
            .HasForeignKey(line => new { line.ReceiptValueId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Item>()
            .WithMany()
            .HasPrincipalKey(item => new { item.Id, item.ShopId })
            .HasForeignKey(line => new { line.ItemId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Service>()
            .WithMany()
            .HasPrincipalKey(service => new { service.Id, service.ShopId })
            .HasForeignKey(line => new { line.ServiceId, line.ShopId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
