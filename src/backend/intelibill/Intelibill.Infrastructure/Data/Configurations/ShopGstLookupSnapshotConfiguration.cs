using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ShopGstLookupSnapshotConfiguration : IEntityTypeConfiguration<ShopGstLookupSnapshot>
{
    public void Configure(EntityTypeBuilder<ShopGstLookupSnapshot> builder)
    {
        builder.ToTable("shop_gst_lookup_snapshots", table =>
            table.HasCheckConstraint("ck_shop_gst_lookup_snapshots_response_object", "jsonb_typeof(response_json) = 'object'"));

        builder.HasKey(snapshot => snapshot.ShopId);
        builder.Property(snapshot => snapshot.ShopId).ValueGeneratedNever();
        builder.Property(snapshot => snapshot.Gstin).HasMaxLength(Gstin.Length).IsRequired();
        builder.Property(snapshot => snapshot.Provider).HasMaxLength(40).IsRequired();
        builder.Property(snapshot => snapshot.ResponseJson).HasColumnType("jsonb").IsRequired();

        builder.HasOne<Shop>()
            .WithOne("GstLookupSnapshot")
            .HasForeignKey<ShopGstLookupSnapshot>(snapshot => snapshot.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
