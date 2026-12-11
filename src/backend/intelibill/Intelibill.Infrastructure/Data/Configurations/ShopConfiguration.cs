using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ShopConfiguration : IEntityTypeConfiguration<Shop>
{
    public void Configure(EntityTypeBuilder<Shop> builder)
    {
        builder.ToTable("shops", table =>
        {
            table.HasCheckConstraint(
                "ck_shops_gst_registration_date",
                "gst_registration_date IS NULL OR gst_registration_date >= DATE '2017-07-01'");
            table.HasCheckConstraint(
                "ck_shops_tax_profile_revision",
                "tax_profile_revision >= 0");
            table.HasCheckConstraint(
                "ck_shops_gst_conversion_revision",
                "gst_conversion_revision IS NULL OR gst_conversion_revision >= 1");
        });

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Name)
            .IsRequired()
            .HasMaxLength(160);

        builder.Property(s => s.Address)
            .IsRequired()
            .HasMaxLength(320);

        builder.Property(s => s.City)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(s => s.State)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(s => s.Pincode)
            .IsRequired()
            .HasMaxLength(16);

        builder.Property(s => s.ContactPerson)
            .HasMaxLength(120);

        builder.Property(s => s.MobileNumber)
            .HasMaxLength(32);

        ConfigureTaxProfile(builder);
    }

    private static void ConfigureTaxProfile(EntityTypeBuilder<Shop> builder)
    {
        builder.Property(s => s.GstNumber)
            .HasMaxLength(20);

        builder.Property(s => s.LegalName)
            .HasMaxLength(Shop.MaxLegalNameLength);

        builder.Property(s => s.StateCode)
            .HasMaxLength(2);

        builder.Property(s => s.BusinessTimeZoneId)
            .HasColumnName("business_time_zone")
            .IsRequired()
            .HasMaxLength(64)
            .HasDefaultValue(BusinessTimeZones.DefaultId);

        builder.Property(s => s.SupplierPayableBasis).HasDefaultValue(SupplierPayableBasis.ReceiptLots);
        builder.Property(s => s.InventoryCostBasis).HasDefaultValue(InventoryCostBasis.TaxInclusiveAsRecorded);

        builder.Property(s => s.TaxRegime)
            .IsRequired();

        builder.Property(s => s.InvoiceSeriesCode)
            .IsRequired()
            .HasMaxLength(InvoiceNumberFormat.MaxSeriesCodeLength)
            .HasDefaultValue(InvoiceNumberFormat.DefaultSeriesCode);

        builder.Property(s => s.CreditNoteSeriesCode)
            .IsRequired()
            .HasMaxLength(InvoiceNumberFormat.MaxSeriesCodeLength)
            .HasDefaultValue(InvoiceNumberFormat.DefaultCreditNoteSeriesCode);

        builder.Property(s => s.EInvoiceStatus)
            .IsRequired();

        builder.Property(s => s.TaxProfileRevision)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(s => s.TaxProfileActivatedAt);
        builder.Property(s => s.GstConversionRevision);
        builder.Property(s => s.OfflineCutoverDrainStartedAt);

        builder.Ignore(s => s.SellerRegistrationKey);

        builder.HasMany(s => s.Memberships)
            .WithOne(sm => sm.Shop)
            .HasForeignKey(sm => sm.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
