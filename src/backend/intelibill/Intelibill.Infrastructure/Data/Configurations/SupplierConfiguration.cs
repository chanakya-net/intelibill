using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.HasKey(s => s.Id);

        builder.Property(s => s.ShopId)
            .IsRequired();

        builder.Property(s => s.Name)
            .IsRequired()
            .HasMaxLength(180);

        builder.Property(s => s.IsSystem)
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(s => s.ContactPersonName)
            .HasMaxLength(120);

        builder.Property(s => s.ContactPersonPhone)
            .HasMaxLength(32);

        builder.Property(s => s.Address)
            .HasMaxLength(320);

        builder.Property(s => s.City)
            .HasMaxLength(120);

        ConfigureGstProfile(builder);

        builder.Property(s => s.Pin)
            .HasMaxLength(16);

        builder.Property(s => s.IsActive)
            .IsRequired();

        builder.Property(s => s.IsPreferred)
            .IsRequired();

        builder.HasIndex(s => s.ShopId);
        builder.HasIndex(s => new { s.ShopId, s.IsActive });
        builder.HasIndex(s => new { s.ShopId, s.IsSystem })
            .IsUnique()
            .HasFilter("is_system = true");

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(s => s.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureGstProfile(EntityTypeBuilder<Supplier> builder)
    {
        builder.Property(s => s.StateCode).HasMaxLength(2);
        builder.Property(s => s.Gstin).HasMaxLength(Gstin.Length);
        builder.Property(s => s.Pan).HasMaxLength(Pan.Length);
        builder.Property(s => s.LegalName).HasMaxLength(SupplierGstProfile.LegalNameMaxLength);

        builder.Property(s => s.RegistrationType)
            .HasConversion(
                type => type.ToString().ToUpperInvariant(),
                value => Enum.Parse<SupplierRegistrationType>(value, true))
            .HasMaxLength(16)
            .HasDefaultValue(SupplierRegistrationType.Unregistered)
            .IsRequired();

        builder.HasIndex(s => new { s.ShopId, s.Gstin })
            .HasDatabaseName(SupplierConstraints.GstinUnique)
            .HasFilter("gstin IS NOT NULL")
            .IsUnique();

        builder.ToTable("suppliers", table =>
        {
            table.HasCheckConstraint("ck_suppliers_registration_type",
                "registration_type IN ('REGULAR', 'COMPOSITION', 'UNREGISTERED', 'OVERSEAS', 'SEZ')");
            table.HasCheckConstraint("ck_suppliers_gstin_required",
                "(registration_type IN ('REGULAR', 'COMPOSITION', 'SEZ')) = (gstin IS NOT NULL)");
            table.HasCheckConstraint("ck_suppliers_overseas_gst_profile",
                "CASE WHEN registration_type = 'OVERSEAS' THEN state_code IS NOT DISTINCT FROM '96' AND pan IS NULL "
                + "ELSE state_code IS DISTINCT FROM '96' END");
        });
    }
}
