using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class NotificationPlanningScheduleRecordConfiguration
    : IEntityTypeConfiguration<NotificationPlanningScheduleRecord>
{

    public void Configure(EntityTypeBuilder<NotificationPlanningScheduleRecord> builder)
    {
        builder.ToTable("notification_planning_schedule", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AccountId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<NotificationPlanningScheduleRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ChangePending)
            .HasColumnName("change_pending")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.PlanAt)
            .HasColumnName("plan_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasDefaultValueSql("1")
            .ValueGeneratedNever()
            .IsRequired(true);
    }
}
