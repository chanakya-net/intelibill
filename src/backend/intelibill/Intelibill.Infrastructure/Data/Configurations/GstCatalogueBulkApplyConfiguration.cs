using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstCatalogueBulkApplyConfiguration : IEntityTypeConfiguration<GstCatalogueBulkApply>
{
    public void Configure(EntityTypeBuilder<GstCatalogueBulkApply> builder)
    {
        builder.ToTable("gst_catalogue_bulk_applies", t =>
        {
            t.HasCheckConstraint("ck_gst_catalogue_bulk_applies_policy", "price_policy BETWEEN 1 AND 2");
            t.HasCheckConstraint("ck_gst_catalogue_bulk_applies_status", "status BETWEEN 1 AND 3");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ShopId).IsRequired();
        builder.Property(x => x.ScanId).IsRequired();
        builder.Property(x => x.OperationKey).IsRequired().HasMaxLength(128);
        builder.Property(x => x.RequestHash).IsRequired().HasMaxLength(64);
        builder.Property(x => x.ActivationRevision).IsRequired();
        builder.Property(x => x.PricePolicy).IsRequired();
        builder.Property(x => x.Status).IsRequired();
        builder.Property(x => x.RequestedByUserId).IsRequired();
        builder.Property(x => x.TotalCount).IsRequired();
        builder.Property(x => x.AppliedCount).IsRequired();
        builder.Property(x => x.StaleCount).IsRequired();
        builder.Property(x => x.FailedCount).IsRequired();
        builder.Property(x => x.ResultsJson).IsRequired().HasColumnType("jsonb");
        builder.Property(x => x.CompletedAt);

        builder.HasIndex(x => new { x.ShopId, x.OperationKey })
            .IsUnique();
        builder.HasIndex(x => new { x.ShopId, x.ScanId, x.CreatedAt });

        builder.HasOne<GstCatalogueScan>()
            .WithMany()
            .HasForeignKey(x => new { x.ScanId, x.ShopId })
            .HasPrincipalKey(s => new { s.Id, s.ShopId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
