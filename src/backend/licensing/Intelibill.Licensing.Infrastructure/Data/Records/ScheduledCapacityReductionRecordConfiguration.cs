using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledCapacityReductionRecordConfiguration
    : IEntityTypeConfiguration<ScheduledCapacityReductionRecord>
{

    public void Configure(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder.ToTable("scheduled_capacity_reductions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ScheduleId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
        ConfigureColumns4(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        ConfigureColumns3Fields1(builder);
        ConfigureColumns3Fields2(builder);
        ConfigureColumns3Fields3(builder);
    }

    private static void ConfigureColumns4(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.ReserveExpiresAt)
            .HasColumnName("reserve_expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.SuccessorTermId)
            .HasColumnName("successor_term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.SnapshotHash)
            .HasColumnName("snapshot_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Snapshot)
            .HasColumnName("snapshot")
            .HasColumnType("jsonb")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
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
            .Property(record => record.PreviewId)
            .HasColumnName("preview_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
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
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.Conflicts)
            .HasColumnName("conflicts")
            .HasColumnType("jsonb")
            .IsRequired(false);
        builder
            .Property(record => record.TargetPlanVersionId)
            .HasColumnName("target_plan_version_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.PriorCapacity)
            .HasColumnName("prior_capacity")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.TargetCapacity)
            .HasColumnName("target_capacity")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.PriorMemberAllowance)
            .HasColumnName("prior_member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.TargetMemberAllowance)
            .HasColumnName("target_member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.TargetMode)
            .HasColumnName("target_mode")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.SourceShopCount)
            .HasColumnName("source_shop_count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.SourceShopHash)
            .HasColumnName("source_shop_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RetainedShopCount)
            .HasColumnName("retained_shop_count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.RetainedShopHash)
            .HasColumnName("retained_shop_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.ObservationDigest)
            .HasColumnName("observation_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns3Fields1(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RenewalEndsAt)
            .HasColumnName("renewal_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedSourceRevision)
            .HasColumnName("expected_source_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ResolutionGeneration)
            .HasColumnName("resolution_generation")
            .HasColumnType("bigint")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns3Fields2(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ReceiptId)
            .HasColumnName("receipt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.PaymentEffectiveAt)
            .HasColumnName("payment_effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.GraceDaysIncluded)
            .HasColumnName("grace_days_included")
            .HasColumnType("integer")
            .IsRequired(false);
        builder
            .Property(record => record.FundedAt)
            .HasColumnName("funded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns3Fields3(EntityTypeBuilder<ScheduledCapacityReductionRecord> builder)
    {
        builder
            .Property(record => record.ReserveEvent)
            .HasColumnName("reserve_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ConsumeEvent)
            .HasColumnName("consume_event")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
