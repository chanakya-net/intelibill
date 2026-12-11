using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class DueScheduledCapacityReductionsResultConfiguration
    : IEntityTypeConfiguration<DueScheduledCapacityReductionsResult>
{

    public void Configure(EntityTypeBuilder<DueScheduledCapacityReductionsResult> builder)
    {
        builder.HasNoKey().ToFunction("due_scheduled_capacity_reductions");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DueScheduledCapacityReductionsResult> builder)
    {
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid");
    }
}
