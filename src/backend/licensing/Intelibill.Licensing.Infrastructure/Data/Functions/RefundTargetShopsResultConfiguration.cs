using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class RefundTargetShopsResultConfiguration
    : IEntityTypeConfiguration<RefundTargetShopsResult>
{

    public void Configure(EntityTypeBuilder<RefundTargetShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("refund_target_shops");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundTargetShopsResult> builder)
    {
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text");
        builder
            .Property(row => row.Restricted)
            .HasColumnName("restricted")
            .HasColumnType("boolean");
        builder
            .Property(row => row.ScheduledRestrictionAt)
            .HasColumnName("scheduled_restriction_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.Closed)
            .HasColumnName("closed")
            .HasColumnType("boolean");
        builder
            .Property(row => row.CourtesyEndsAt)
            .HasColumnName("courtesy_ends_at")
            .HasColumnType("timestamp with time zone");
    }
}
