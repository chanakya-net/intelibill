using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class PartyGstLookupSnapshotConfiguration : IEntityTypeConfiguration<PartyGstLookupSnapshot>
{
    public void Configure(EntityTypeBuilder<PartyGstLookupSnapshot> builder)
    {
        builder.ToTable("party_gst_lookup_snapshots", table =>
        {
            table.HasCheckConstraint("ck_party_gst_lookup_snapshots_response_object", "jsonb_typeof(response_json) = 'object'");
            table.HasCheckConstraint("ck_party_gst_lookup_snapshots_one_party", "(customer_id IS NULL) <> (supplier_id IS NULL)");
        });

        builder.HasKey(snapshot => snapshot.Id).HasName(PartyGstLookupConstraints.PrimaryKey);
        builder.Property(snapshot => snapshot.Id).ValueGeneratedNever();
        builder.Property(snapshot => snapshot.Gstin).HasMaxLength(Gstin.Length).IsRequired();
        builder.Property(snapshot => snapshot.Provider).HasMaxLength(40).IsRequired();
        builder.Property(snapshot => snapshot.ResponseJson).HasColumnType("jsonb").IsRequired();

        builder.HasIndex(snapshot => snapshot.ShopId);

        builder.HasOne<Customer>()
            .WithOne()
            .HasForeignKey<PartyGstLookupSnapshot>(snapshot => new { snapshot.CustomerId, snapshot.ShopId })
            .HasPrincipalKey<Customer>(customer => new { customer.Id, customer.ShopId })
            .HasConstraintName("fk_party_gst_lookup_snapshots_customers")
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Supplier>()
            .WithOne()
            .HasForeignKey<PartyGstLookupSnapshot>(snapshot => new { snapshot.SupplierId, snapshot.ShopId })
            .HasPrincipalKey<Supplier>(supplier => new { supplier.Id, supplier.ShopId })
            .HasConstraintName("fk_party_gst_lookup_snapshots_suppliers")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
