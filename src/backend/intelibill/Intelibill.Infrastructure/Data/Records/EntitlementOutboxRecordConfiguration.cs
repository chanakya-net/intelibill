using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class EntitlementOutboxRecordConfiguration
    : IEntityTypeConfiguration<EntitlementOutboxRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementOutboxRecord> builder)
    {
        builder.ToTable("entitlement_outbox", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementOutboxRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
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
            .Property(record => record.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasDefaultValueSql("'Pending'::text")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.NextAttemptAt)
            .HasColumnName("next_attempt_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.LeaseToken)
            .HasColumnName("lease_token")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.LeaseExpiresAt)
            .HasColumnName("lease_expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.Attempts)
            .HasColumnName("attempts")
            .HasColumnType("integer")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.LastFailure)
            .HasColumnName("last_failure")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.AckConfirmedAt)
            .HasColumnName("ack_confirmed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
