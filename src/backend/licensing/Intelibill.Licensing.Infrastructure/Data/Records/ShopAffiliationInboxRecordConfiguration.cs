using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopAffiliationInboxRecordConfiguration
    : IEntityTypeConfiguration<ShopAffiliationInboxRecord>
{

    public void Configure(EntityTypeBuilder<ShopAffiliationInboxRecord> builder)
    {
        builder.ToTable("shop_affiliation_inbox", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopAffiliationInboxRecord> builder)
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
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
