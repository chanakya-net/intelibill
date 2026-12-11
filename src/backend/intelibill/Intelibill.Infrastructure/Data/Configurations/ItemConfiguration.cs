using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> builder)
    {
        builder.ToTable("items", t =>
        {
            t.HasCheckConstraint("ck_items_quantity_scale", "quantity_scale BETWEEN 0 AND 3");
            t.HasCheckConstraint("ck_items_supply_class", "supply_class BETWEEN 1 AND 4");
            t.HasCheckConstraint(
                "ck_items_sales_gst_approved_revision",
                "sales_gst_approved_revision IS NULL OR sales_gst_approved_revision >= 1");
        });

        builder.HasKey(i => i.Id);

        builder.Property(i => i.ShopId)
            .IsRequired();

        builder.Property(i => i.Name)
            .IsRequired()
            .HasMaxLength(180);

        builder.Property(i => i.Description)
            .HasMaxLength(1000);

        builder.Property(i => i.Uom)
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(i => i.Barcode)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(i => i.IsActive)
            .IsRequired();

        builder.Property(i => i.CreatedBy)
            .IsRequired();

        builder.Property(i => i.UpdatedBy);

        ConfigureTaxAndUnits(builder);
    }

    private static void ConfigureTaxAndUnits(EntityTypeBuilder<Item> builder)
    {
        builder.Property(i => i.HsnCode)
            .HasMaxLength(20);

        builder.Property(i => i.DefaultTaxRatePercent)
            .IsRequired()
            .HasPrecision(5, 2)
            .HasDefaultValue(0m);

        builder.Property(i => i.DefaultTaxIncluded)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(i => i.SupplyClass)
            .IsRequired()
            .HasDefaultValue(GstSupplyClass.Taxable)
            .HasSentinel((GstSupplyClass)0);

        builder.Property(i => i.SalesGstApprovedRevision);
        builder.Property(i => i.SalesGstApprovedAt);
        builder.Property(i => i.SalesGstApprovedByUserId);

        builder.Property(i => i.UnitCode)
            .HasMaxLength(8);

        builder.Property(i => i.QuantityScale)
            .IsRequired()
            .HasColumnType("smallint")
            .HasDefaultValue(0);

        builder.HasIndex(i => new { i.ShopId, i.Barcode })
            .IsUnique();

        builder.HasIndex(i => new { i.ShopId, i.Name });
        builder.HasIndex(i => new { i.ShopId, i.IsActive });
        builder.HasIndex(i => new { i.Id, i.ShopId })
            .IsUnique();

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(i => i.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
