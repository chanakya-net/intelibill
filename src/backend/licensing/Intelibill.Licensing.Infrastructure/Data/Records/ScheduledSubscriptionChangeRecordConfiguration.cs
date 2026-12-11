using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledSubscriptionChangeRecordConfiguration
    : IEntityTypeConfiguration<ScheduledSubscriptionChangeRecord>
{

    public void Configure(EntityTypeBuilder<ScheduledSubscriptionChangeRecord> builder)
    {
        builder.ToTable("scheduled_subscription_changes", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ChangeId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ScheduledSubscriptionChangeRecord> builder)
    {
        builder
            .Property(record => record.ChangeId)
            .HasColumnName("change_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PolicyVersion)
            .HasColumnName("policy_version")
            .HasColumnType("text")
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
        builder
            .Property(record => record.WithdrawsChangeId)
            .HasColumnName("withdraws_change_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
