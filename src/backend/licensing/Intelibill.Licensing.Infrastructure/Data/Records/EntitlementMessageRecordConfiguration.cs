using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementMessageRecordConfiguration
    : IEntityTypeConfiguration<EntitlementMessageRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementMessageRecord> builder)
    {
        builder.ToTable("entitlement_messages", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementMessageRecord> builder)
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
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Payload)
            .HasColumnName("payload")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
