using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityReductionPreviewRecordConfiguration
    : IEntityTypeConfiguration<CapacityReductionPreviewRecord>
{

    public void Configure(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
        builder.ToTable("capacity_reduction_previews", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.PreviewId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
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

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PreviewId)
            .HasColumnName("preview_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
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
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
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
            .Property(record => record.SourcePlanVersionId)
            .HasColumnName("source_plan_version_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.TargetPlanVersionId)
            .HasColumnName("target_plan_version_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PriorCapacity)
            .HasColumnName("prior_capacity")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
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
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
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
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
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
        builder
            .Property(record => record.CurrentStartsAt)
            .HasColumnName("current_starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.CurrentPaidThrough)
            .HasColumnName("current_paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RenewalEndsAt)
            .HasColumnName("renewal_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<CapacityReductionPreviewRecord> builder)
    {
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
