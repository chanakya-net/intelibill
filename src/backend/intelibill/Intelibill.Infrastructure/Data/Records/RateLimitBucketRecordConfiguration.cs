using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class RateLimitBucketRecordConfiguration
    : IEntityTypeConfiguration<RateLimitBucketRecord>
{

    public void Configure(EntityTypeBuilder<RateLimitBucketRecord> builder)
    {
        builder.ToTable("rate_limit_buckets", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.PolicyId, record.BucketKey });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RateLimitBucketRecord> builder)
    {
        builder
            .Property(record => record.PolicyId)
            .HasColumnName("policy_id")
            .HasColumnType("character varying(200)")
            .ValueGeneratedNever()
            .HasMaxLength(200)
            .IsRequired(true);
        builder
            .Property(record => record.BucketKey)
            .HasColumnName("bucket_key")
            .HasColumnType("character varying(128)")
            .ValueGeneratedNever()
            .HasMaxLength(128)
            .IsRequired(true);
        builder
            .Property(record => record.WindowStart)
            .HasColumnName("window_start")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.WindowSeconds)
            .HasColumnName("window_seconds")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.Count)
            .HasColumnName("count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.BlockedUntil)
            .HasColumnName("blocked_until")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
