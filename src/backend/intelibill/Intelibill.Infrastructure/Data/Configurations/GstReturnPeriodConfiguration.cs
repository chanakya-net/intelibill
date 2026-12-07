using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstReturnPeriodConfiguration : IEntityTypeConfiguration<GstReturnPeriod>
{
    public void Configure(EntityTypeBuilder<GstReturnPeriod> builder)
    {
        builder.ToTable("gst_return_periods", table =>
        {
            table.HasCheckConstraint("ck_gst_return_periods_return_type", "return_type IN (1, 2, 3)");
            table.HasCheckConstraint("ck_gst_return_periods_period_kind", "period_kind IN (1, 2)");
            table.HasCheckConstraint("ck_gst_return_periods_status", "status IN (1, 2, 3)");
            table.HasCheckConstraint(
                "ck_gst_return_periods_range",
                "period_end >= period_start AND extract(day from period_start) = 1");
            table.HasCheckConstraint(
                "ck_gst_return_periods_prepared",
                "status <> 2 OR (prepared_at IS NOT NULL AND prepared_by_user_id IS NOT NULL AND prepared_hash IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_gst_return_periods_filed",
                "status <> 3 OR (filed_at IS NOT NULL AND filed_on IS NOT NULL AND filed_by_user_id IS NOT NULL " +
                "AND arn IS NOT NULL AND filed_figures_json IS NOT NULL AND filed_hash IS NOT NULL)");
        });

        builder.HasKey(p => p.Id);
        builder.HasAlternateKey(p => new { p.ShopId, p.Id });

        builder.Property(p => p.ShopId).IsRequired();
        builder.Property(p => p.Gstin).HasMaxLength(Gstin.Length).IsRequired();
        builder.Property(p => p.ReturnType).IsRequired();
        builder.Property(p => p.PeriodKind).IsRequired();
        builder.Property(p => p.PeriodStart).IsRequired();
        builder.Property(p => p.PeriodEnd).IsRequired();
        builder.Property(p => p.Status).IsRequired();

        builder.Property(p => p.PreparedFiguresJson).HasColumnType("jsonb");
        builder.Property(p => p.PreparedHash).HasMaxLength(GstArn.HashLength);
        builder.Property(p => p.Arn).HasMaxLength(GstArn.Length);
        builder.Property(p => p.FiledFiguresJson).HasColumnType("jsonb");
        builder.Property(p => p.FiledHash).HasMaxLength(GstArn.HashLength);

        builder.HasIndex(p => new { p.ShopId, p.Gstin, p.ReturnType, p.PeriodStart }).IsUnique();
        builder.HasIndex(p => new { p.ShopId, p.PeriodStart });

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(p => p.ShopId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
