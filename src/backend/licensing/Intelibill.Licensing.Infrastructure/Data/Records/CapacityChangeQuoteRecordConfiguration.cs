using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityChangeQuoteRecordConfiguration
    : IEntityTypeConfiguration<CapacityChangeQuoteRecord>
{

    public void Configure(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder.ToTable("capacity_change_quotes", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.QuoteId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
        ConfigureColumns4(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        ConfigureColumns3Fields1(builder);
        ConfigureColumns3Fields2(builder);
        ConfigureColumns3Fields3(builder);
    }

    private static void ConfigureColumns4(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('QTE'::text)")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.QuoteId)
            .HasColumnName("quote_id")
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

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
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
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.SourcePlanVersionId)
            .HasColumnName("source_plan_version_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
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

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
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
        builder
            .Property(record => record.TargetMemberAllowance)
            .HasColumnName("target_member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ShopCount)
            .HasColumnName("shop_count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ShopHash)
            .HasColumnName("shop_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PurchasedGrossPaise)
            .HasColumnName("purchased_gross_paise")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.TargetGrossPaise)
            .HasColumnName("target_gross_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.DifferencePaise)
            .HasColumnName("difference_paise")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(false);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder
            .Property(record => record.IntervalStartsAt)
            .HasColumnName("interval_starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PaidThrough)
            .HasColumnName("paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns3Fields1(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder
            .Property(record => record.TotalSeconds)
            .HasColumnName("total_seconds")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.RemainingSeconds)
            .HasColumnName("remaining_seconds")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.ProrationVersion)
            .HasColumnName("proration_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns3Fields2(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
    {
        builder
            .Property(record => record.ProviderEnvironment)
            .HasColumnName("provider_environment")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.ProviderConfigurationVersion)
            .HasColumnName("provider_configuration_version")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.RoutingRevision)
            .HasColumnName("routing_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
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

    private static void ConfigureColumns3Fields3(EntityTypeBuilder<CapacityChangeQuoteRecord> builder)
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
}
