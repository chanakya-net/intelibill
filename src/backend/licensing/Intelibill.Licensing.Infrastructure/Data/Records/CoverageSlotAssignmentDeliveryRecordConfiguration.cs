using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageSlotAssignmentDeliveryRecordConfiguration
    : IEntityTypeConfiguration<CoverageSlotAssignmentDeliveryRecord>
{

    public void Configure(EntityTypeBuilder<CoverageSlotAssignmentDeliveryRecord> builder)
    {
        builder.ToTable("coverage_slot_assignment_deliveries", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AssignmentId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageSlotAssignmentDeliveryRecord> builder)
    {
        builder
            .Property(record => record.AssignmentId)
            .HasColumnName("assignment_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
