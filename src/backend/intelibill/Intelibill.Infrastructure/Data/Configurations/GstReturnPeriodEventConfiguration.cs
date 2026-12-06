using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class GstReturnPeriodEventConfiguration : IEntityTypeConfiguration<GstReturnPeriodEvent>
{
    public void Configure(EntityTypeBuilder<GstReturnPeriodEvent> builder)
    {
        builder.ToTable("gst_return_period_events", table =>
        {
            table.HasCheckConstraint("ck_gst_return_period_events_action", "action IN (1, 2, 3)");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.ShopId).IsRequired();
        builder.Property(e => e.GstReturnPeriodId).IsRequired();
        builder.Property(e => e.Action).IsRequired();
        builder.Property(e => e.Hash).HasMaxLength(GstArn.HashLength);
        builder.Property(e => e.Arn).HasMaxLength(GstArn.Length);
        builder.Property(e => e.Reason).HasMaxLength(GstReturnPeriod.MaxReasonLength);
        builder.Property(e => e.ActorUserId).IsRequired();
        builder.Property(e => e.OccurredAt).IsRequired();

        builder.HasIndex(e => new { e.ShopId, e.GstReturnPeriodId, e.OccurredAt });

        builder.HasOne<GstReturnPeriod>()
            .WithMany()
            .HasForeignKey(e => e.GstReturnPeriodId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(e => e.ShopId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
