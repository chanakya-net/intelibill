using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstOutwardLineConfiguration : IEntityTypeConfiguration<GstOutwardLine>
{
    public void Configure(EntityTypeBuilder<GstOutwardLine> builder)
    {
        ConfigureTableConstraints(builder);
        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();

        builder.Property(line => line.ShopId).IsRequired();
        builder.Property(line => line.Gstin).HasMaxLength(15).IsRequired();
        builder.Property(line => line.SellerTaxRegime).IsRequired();
        builder.Property(line => line.DocKind).IsRequired();
        builder.Property(line => line.EntryKind).IsRequired();
        builder.Property(line => line.ReversesLineId);
        builder.Property(line => line.DocType).IsRequired();
        builder.Property(line => line.DocSeries).HasMaxLength(4).IsRequired();
        builder.Property(line => line.DocNumber).HasMaxLength(40).IsRequired();
        builder.Property(line => line.DocDate).IsRequired();
        builder.Property(line => line.ReturnPeriod).IsRequired();
        builder.Property(line => line.FiscalYearStart).IsRequired();
        builder.Property(line => line.SaleId);
        builder.Property(line => line.SaleReturnId);
        builder.Property(line => line.OriginalDocNumber).HasMaxLength(40);
        builder.Property(line => line.OriginalDocDate);
        builder.Property(line => line.BuyerGstin).HasMaxLength(15);
        builder.Property(line => line.BuyerStateCode).HasColumnType("char(2)").HasMaxLength(2);
        builder.Property(line => line.BuyerRegType).IsRequired();
        builder.Property(line => line.PlaceOfSupply).HasColumnType("char(2)").HasMaxLength(2).IsRequired();
        builder.Property(line => line.IsInterstate).IsRequired();
        builder.Property(line => line.ReverseCharge).IsRequired();
        builder.Property(line => line.LineNumber).IsRequired();
        builder.Property(line => line.SupplyClass).IsRequired();
        builder.Property(line => line.NeedsClassReview).IsRequired();
        builder.Property(line => line.HsnSac).HasMaxLength(8);
        builder.Property(line => line.Uqc).HasMaxLength(10).IsRequired();
        builder.Property(line => line.Quantity).HasPrecision(18, 3).IsRequired();
        builder.Property(line => line.RatePercent).HasPrecision(5, 2).IsRequired();
        builder.Property(line => line.TaxableValue).HasPrecision(18, 2).IsRequired();
        builder.Property(line => line.Igst).HasPrecision(18, 2).IsRequired();
        builder.Property(line => line.Cgst).HasPrecision(18, 2).IsRequired();
        builder.Property(line => line.SgstUtgst).HasPrecision(18, 2).IsRequired();
        builder.Property(line => line.Cess).HasPrecision(18, 2).IsRequired();
        builder.Property(line => line.IsUnionTerritoryTax).IsRequired();
        builder.Property(line => line.InvoiceValue).HasPrecision(18, 2).IsRequired();
        builder.Property(line => line.SnapshotVersion).IsRequired();
        builder.Property(line => line.CreatedAt).IsRequired();

        ConfigureIndexesAndRelationships(builder);
    }

    private static void ConfigureTableConstraints(EntityTypeBuilder<GstOutwardLine> builder)
    {
        builder.ToTable("gst_outward_lines", table =>
        {
            table.HasCheckConstraint(
                "ck_gst_outward_lines_doc_kind",
                "doc_kind IN (1, 2)");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_entry_kind",
                "entry_kind IN (1, 2)");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_source",
                "num_nonnulls(sale_id, sale_return_id) = 1 " +
                "AND (doc_kind = 1) = (sale_id IS NOT NULL) " +
                "AND (doc_kind <> 2 OR (original_doc_number IS NOT NULL AND original_doc_date IS NOT NULL))");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_cancellation_ref",
                "(entry_kind = 2) = (reverses_line_id IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_sign",
                "(((doc_kind = 2) <> (entry_kind = 2)) " +
                "AND taxable_value <= 0 AND igst <= 0 AND cgst <= 0 AND sgst_utgst <= 0 " +
                "AND cess <= 0 AND quantity <= 0 AND invoice_value <= 0) " +
                "OR (((doc_kind = 2) = (entry_kind = 2)) " +
                "AND taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 " +
                "AND cess >= 0 AND quantity >= 0 AND invoice_value >= 0)");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_tax_head",
                "(NOT is_interstate OR (cgst = 0 AND sgst_utgst = 0)) AND (is_interstate OR igst = 0)");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_supply_class_tax",
                "supply_class = 1 OR (igst = 0 AND cgst = 0 AND sgst_utgst = 0 AND cess = 0)");
            table.HasCheckConstraint(
                "ck_gst_outward_lines_enums_and_ranges",
                "supply_class BETWEEN 1 AND 4 " +
                "AND buyer_reg_type BETWEEN 0 AND 4 " +
                "AND seller_tax_regime IN (1, 2) " +
                "AND return_period % 100 BETWEEN 1 AND 12 " +
                "AND return_period >= 201707 " +
                "AND line_number > 0 " +
                "AND rate_percent >= 0");
        });
    }

    private static void ConfigureIndexesAndRelationships(EntityTypeBuilder<GstOutwardLine> builder)
    {
        builder.HasIndex(line => new { line.ShopId, line.ReturnPeriod })
            .HasDatabaseName("ix_gst_outward_lines_shop_id_return_period");

        builder.HasIndex(line => new { line.ShopId, line.Gstin, line.DocNumber })
            .HasDatabaseName("ix_gst_outward_lines_shop_id_gstin_doc_number");

        builder.HasIndex(line => new { line.SaleId, line.LineNumber })
            .HasDatabaseName("ux_gst_outward_lines_sale_line")
            .IsUnique()
            .HasFilter("sale_id IS NOT NULL");

        builder.HasIndex(line => new { line.SaleReturnId, line.EntryKind, line.LineNumber })
            .HasDatabaseName("ux_gst_outward_lines_sale_return_line")
            .IsUnique()
            .HasFilter("sale_return_id IS NOT NULL");

        builder.HasIndex(line => line.ReversesLineId)
            .HasDatabaseName("ux_gst_outward_lines_reverses_line_id")
            .IsUnique()
            .HasFilter("reverses_line_id IS NOT NULL");

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(line => line.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<GstOutwardLine>()
            .WithMany()
            .HasForeignKey(line => line.ReversesLineId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
