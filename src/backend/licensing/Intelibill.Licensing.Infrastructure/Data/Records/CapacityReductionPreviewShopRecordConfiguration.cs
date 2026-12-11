using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityReductionPreviewShopRecordConfiguration
    : IEntityTypeConfiguration<CapacityReductionPreviewShopRecord>
{

    public void Configure(EntityTypeBuilder<CapacityReductionPreviewShopRecord> builder)
    {
        builder.ToTable("capacity_reduction_preview_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.PreviewId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CapacityReductionPreviewShopRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PreviewId)
            .HasColumnName("preview_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActiveMembers)
            .HasColumnName("active_members")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.SeatHash)
            .HasColumnName("seat_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ExceedsAllowance)
            .HasColumnName("exceeds_allowance")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
