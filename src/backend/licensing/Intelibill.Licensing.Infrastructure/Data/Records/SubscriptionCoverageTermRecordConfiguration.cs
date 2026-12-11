using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class SubscriptionCoverageTermRecordConfiguration
    : IEntityTypeConfiguration<SubscriptionCoverageTermRecord>
{

    public void Configure(EntityTypeBuilder<SubscriptionCoverageTermRecord> builder)
    {
        builder.ToTable("subscription_coverage_terms", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TermId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<SubscriptionCoverageTermRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Mode)
            .HasColumnName("mode")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Capacity)
            .HasColumnName("capacity")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.EndsAt)
            .HasColumnName("ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('TRM'::text)")
            .IsRequired(true);
    }
}
