using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ClaimableGstCatalogueScanShopsResultConfiguration
    : IEntityTypeConfiguration<ClaimableGstCatalogueScanShopsResult>
{
    public void Configure(EntityTypeBuilder<ClaimableGstCatalogueScanShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("claimable_gst_catalogue_scan_shops");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
    }
}
