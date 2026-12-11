using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledCapacityReductionShopRecordConfiguration
    : IEntityTypeConfiguration<ScheduledCapacityReductionShopRecord>
{

    public void Configure(EntityTypeBuilder<ScheduledCapacityReductionShopRecord> builder)
    {
        builder.ToTable("scheduled_capacity_reduction_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ScheduleId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ScheduledCapacityReductionShopRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Retained)
            .HasColumnName("retained")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.ActiveMembers)
            .HasColumnName("active_members")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.SeatHash)
            .HasColumnName("seat_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
