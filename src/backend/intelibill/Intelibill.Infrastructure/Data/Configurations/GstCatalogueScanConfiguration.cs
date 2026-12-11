using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstCatalogueScanConfiguration : IEntityTypeConfiguration<GstCatalogueScan>
{
    public void Configure(EntityTypeBuilder<GstCatalogueScan> builder)
    {
        builder.ToTable("gst_catalogue_scans", t =>
        {
            t.HasCheckConstraint("ck_gst_catalogue_scans_status", "status BETWEEN 1 AND 5");
            t.HasCheckConstraint("ck_gst_catalogue_scans_target_mode", "target_mode BETWEEN 1 AND 2");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId });

        builder.Property(x => x.ShopId).IsRequired();
        builder.Property(x => x.Status).IsRequired();
        builder.Property(x => x.TargetMode).IsRequired();
        builder.Property(x => x.TargetTaxProfileRevision);
        builder.Property(x => x.TargetTaxRegime).IsRequired();
        builder.Property(x => x.TargetGstin).HasMaxLength(20);
        builder.Property(x => x.TargetStateCode).IsRequired().HasMaxLength(2);
        builder.Property(x => x.TargetEffectiveDate).IsRequired();
        builder.Property(x => x.TargetMinHsnDigits).IsRequired();
        builder.Property(x => x.TargetFingerprint).IsRequired().HasMaxLength(128);
        builder.Property(x => x.RequestedByUserId).IsRequired();
        builder.Property(x => x.GoodsCursorId);
        builder.Property(x => x.ServicesCursorId);
        builder.Property(x => x.GoodsEnumerationComplete).IsRequired();
        builder.Property(x => x.ServicesEnumerationComplete).IsRequired();
        builder.Property(x => x.TotalCount).IsRequired();
        builder.Property(x => x.ScannedCount).IsRequired();
        builder.Property(x => x.ReadyCount).IsRequired();
        builder.Property(x => x.NeedsReviewCount).IsRequired();
        builder.Property(x => x.AppliedCount).IsRequired();
        builder.Property(x => x.FailedCount).IsRequired();
        builder.Property(x => x.AttemptCount).IsRequired();
        builder.Property(x => x.LeaseExpiresAt);
        builder.Property(x => x.LastErrorCode).HasMaxLength(64);
        builder.Property(x => x.CompletedAt);

        builder.HasIndex(x => new { x.ShopId, x.CreatedAt, x.Id });
        builder.HasIndex(x => new { x.ShopId, x.TargetFingerprint, x.Status });

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
