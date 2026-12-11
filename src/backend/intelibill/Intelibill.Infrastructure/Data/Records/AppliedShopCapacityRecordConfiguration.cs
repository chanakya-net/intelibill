using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class AppliedShopCapacityRecordConfiguration
    : IEntityTypeConfiguration<AppliedShopCapacityRecord>
{

    public void Configure(EntityTypeBuilder<AppliedShopCapacityRecord> builder)
    {
        builder.ToTable("applied_shop_capacity", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.ShopId, record.TermId, record.Revision });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<AppliedShopCapacityRecord> builder)
    {
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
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
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationId)
            .HasColumnName("affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AppliedEvent)
            .HasColumnName("applied_event")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Members)
            .HasColumnName("members")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.PaidThrough)
            .HasColumnName("paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
