using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstCatalogueScanRowConfiguration : IEntityTypeConfiguration<GstCatalogueScanRow>
{
    public void Configure(EntityTypeBuilder<GstCatalogueScanRow> builder)
    {
        builder.ToTable("gst_catalogue_scan_rows", t =>
        {
            t.HasCheckConstraint("ck_gst_catalogue_scan_rows_kind", "sellable_kind BETWEEN 1 AND 2");
            t.HasCheckConstraint("ck_gst_catalogue_scan_rows_status", "status BETWEEN 1 AND 5");
            t.HasCheckConstraint("ck_gst_catalogue_scan_rows_current_supply_class", "current_supply_class BETWEEN 1 AND 4");
            t.HasCheckConstraint(
                "ck_gst_catalogue_scan_rows_proposed_supply_class",
                "proposed_supply_class IS NULL OR proposed_supply_class BETWEEN 1 AND 4");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ShopId).IsRequired();
        builder.Property(x => x.ScanId).IsRequired();
        builder.Property(x => x.SellableKind).IsRequired();
        builder.Property(x => x.SellableId).IsRequired();
        builder.Property(x => x.DisplayName).IsRequired().HasMaxLength(256);
        builder.Property(x => x.VariantKey).HasMaxLength(256);
        builder.Property(x => x.Barcode).HasMaxLength(128);
        builder.Property(x => x.Uom).HasMaxLength(32);
        builder.Property(x => x.InputVersion).IsRequired();
        builder.Property(x => x.LotsVersionHash).HasMaxLength(64);
        builder.Property(x => x.CurrentSellingPrice).HasPrecision(18, 2);
        builder.Property(x => x.CurrentHsnCode).HasMaxLength(20);
        builder.Property(x => x.CurrentSupplyClass)
            .IsRequired()
            .HasDefaultValue(GstSupplyClass.Taxable)
            .HasSentinel((GstSupplyClass)0);
        builder.Property(x => x.CurrentTaxRatePercent).HasPrecision(5, 2);
        builder.Property(x => x.CurrentTaxIncluded).IsRequired();
        builder.Property(x => x.Status).IsRequired();
        builder.Property(x => x.ProposedHsnCode).HasMaxLength(20);
        builder.Property(x => x.ProposedSupplyClass);
        builder.Property(x => x.ProposedTaxRatePercent).HasPrecision(5, 2);
        builder.Property(x => x.EvidenceSource).IsRequired().HasMaxLength(32);
        builder.Property(x => x.EvidenceSummary).HasMaxLength(512);
        builder.Property(x => x.EvidenceJson).HasColumnType("jsonb");
        builder.Property(x => x.ReviewReasonCode).HasMaxLength(64);
        builder.Property(x => x.GroupKey).HasMaxLength(128);
        builder.Property(x => x.EvaluatedAt);
        builder.Property(x => x.RowVersion).IsRequired().HasDefaultValue(1);

        builder.HasIndex(x => new { x.ShopId, x.ScanId, x.SellableKind, x.SellableId })
            .IsUnique();
        builder.HasIndex(x => new { x.ShopId, x.ScanId, x.Status, x.DisplayName, x.Id });

        builder.HasOne<GstCatalogueScan>()
            .WithMany()
            .HasForeignKey(x => new { x.ScanId, x.ShopId })
            .HasPrincipalKey(s => new { s.Id, s.ShopId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
