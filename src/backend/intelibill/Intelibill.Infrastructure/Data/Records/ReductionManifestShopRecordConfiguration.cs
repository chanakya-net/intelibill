using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ReductionManifestShopRecordConfiguration
    : IEntityTypeConfiguration<ReductionManifestShopRecord>
{

    public void Configure(EntityTypeBuilder<ReductionManifestShopRecord> builder)
    {
        builder.ToTable("reduction_manifest_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(
                record => new { record.AccountId, record.ScheduleId, record.Generation, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ReductionManifestShopRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PageIndex)
            .HasColumnName("page_index")
            .HasColumnType("integer")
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
            .Property(record => record.Retained)
            .HasColumnName("retained")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedActiveMembers)
            .HasColumnName("expected_active_members")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedSeatHash)
            .HasColumnName("expected_seat_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
