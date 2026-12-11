using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledCapacityReductionResolutionRecordConfiguration
    : IEntityTypeConfiguration<ScheduledCapacityReductionResolutionRecord>
{

    public void Configure(EntityTypeBuilder<ScheduledCapacityReductionResolutionRecord> builder)
    {
        builder.ToTable(
                "scheduled_capacity_reduction_resolutions",
                table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ResolutionId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ScheduledCapacityReductionResolutionRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ResolutionId)
            .HasColumnName("resolution_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ObservationDigest)
            .HasColumnName("observation_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
