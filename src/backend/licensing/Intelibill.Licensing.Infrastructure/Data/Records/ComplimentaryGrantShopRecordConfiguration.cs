using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantShopRecordConfiguration
    : IEntityTypeConfiguration<ComplimentaryGrantShopRecord>
{

    public void Configure(EntityTypeBuilder<ComplimentaryGrantShopRecord> builder)
    {
        builder.ToTable("complimentary_grant_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.GrantId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ComplimentaryGrantShopRecord> builder)
    {
        builder
            .Property(record => record.GrantId)
            .HasColumnName("grant_id")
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
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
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
    }
}
