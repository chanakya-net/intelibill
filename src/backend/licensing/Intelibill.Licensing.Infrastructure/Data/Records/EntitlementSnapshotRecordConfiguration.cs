using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementSnapshotRecordConfiguration
    : IEntityTypeConfiguration<EntitlementSnapshotRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementSnapshotRecord> builder)
    {
        builder.ToTable("entitlement_snapshots", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementSnapshotRecord> builder)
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
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountRevision)
            .HasColumnName("account_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ShopRevision)
            .HasColumnName("shop_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ClosureRevision)
            .HasColumnName("closure_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.PublisherProtocol)
            .HasColumnName("publisher_protocol")
            .HasColumnType("smallint")
            .HasDefaultValueSql("1")
            .ValueGeneratedNever()
            .IsRequired(true);
    }
}
