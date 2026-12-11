using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopRegistrationOutboxRecordConfiguration
    : IEntityTypeConfiguration<ShopRegistrationOutboxRecord>
{

    public void Configure(EntityTypeBuilder<ShopRegistrationOutboxRecord> builder)
    {
        builder.ToTable("shop_registration_outbox", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopRegistrationOutboxRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ShopRegistrationOutboxRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Payload)
            .HasColumnName("payload")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("character varying(64)")
            .HasMaxLength(64)
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ShopRegistrationOutboxRecord> builder)
    {
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasDefaultValueSql("clock_timestamp()")
            .IsRequired(true);
        builder
            .Property(record => record.DueAt)
            .HasColumnName("due_at")
            .HasColumnType("timestamp with time zone")
            .HasDefaultValueSql("clock_timestamp()")
            .IsRequired(true);
        builder
            .Property(record => record.Lease)
            .HasColumnName("lease")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.Attempts)
            .HasColumnName("attempts")
            .HasColumnType("integer")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasDefaultValueSql("'Pending'::text")
            .ValueGeneratedNever()
            .IsRequired(true);
    }
}
