using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ShopGstFilingProfileRevisionConfiguration
    : IEntityTypeConfiguration<ShopGstFilingProfileRevision>
{
    public void Configure(EntityTypeBuilder<ShopGstFilingProfileRevision> builder)
    {
        builder.ToTable("shop_gst_filing_profile_revisions", table =>
        {
            table.HasCheckConstraint(
                "ck_shop_gst_filing_profile_revisions_revision",
                "revision > 0");
            table.HasCheckConstraint(
                "ck_shop_gst_filing_profile_revisions_effective_from_month_start",
                "extract(day from effective_from) = 1");
            table.HasCheckConstraint(
                "ck_shop_gst_filing_profile_revisions_frequency",
                "filing_frequency IN (1, 2)");
            table.HasCheckConstraint(
                "ck_shop_gst_filing_profile_revisions_band",
                "turnover_band IN (1, 2)");
            table.HasCheckConstraint(
                "ck_shop_gst_filing_profile_revisions_quarterly_band",
                "filing_frequency <> 2 OR turnover_band = 1");
            table.HasCheckConstraint(
                "ck_shop_gst_filing_profile_revisions_reason",
                "length(btrim(reason)) BETWEEN 1 AND 500");
        });

        builder.HasKey(revision => revision.Id);

        builder.Property(revision => revision.Revision)
            .IsRequired();
        builder.Property(revision => revision.EffectiveFrom)
            .IsRequired();
        builder.Property(revision => revision.FilingFrequency)
            .IsRequired();
        builder.Property(revision => revision.TurnoverBand)
            .IsRequired();
        builder.Property(revision => revision.DeclaredByUserId)
            .IsRequired();
        builder.Property(revision => revision.DeclaredAt)
            .IsRequired();
        builder.Property(revision => revision.Reason)
            .IsRequired()
            .HasMaxLength(ShopGstFilingProfileRevision.MaxReasonLength);

        builder.HasIndex(revision => new { revision.ShopId, revision.Revision })
            .IsUnique();
        builder.HasIndex(revision => new { revision.ShopId, revision.EffectiveFrom });

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(revision => revision.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopMembership>()
            .WithMany()
            .HasPrincipalKey(membership => new { membership.ShopId, membership.UserId })
            .HasForeignKey(revision => new { revision.ShopId, UserId = revision.DeclaredByUserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
