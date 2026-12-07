using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class Gstr3bAdjustmentConfiguration : IEntityTypeConfiguration<Gstr3bAdjustment>
{
    public void Configure(EntityTypeBuilder<Gstr3bAdjustment> builder)
    {
        builder.ToTable("gstr3b_adjustments", table =>
        {
            table.HasCheckConstraint("ck_gstr3b_adjustment_reason", "length(btrim(reason)) > 0");
            table.HasCheckConstraint("ck_gstr3b_adjustment_amounts",
                "coalesce(taxable_value, 0) >= 0 AND igst >= 0 AND cgst >= 0 AND cess >= 0 AND sgst >= 0 " +
                "AND igst + cgst + sgst + cess > 0");
        });

        builder.HasKey(item => item.Id);
        builder.HasAlternateKey(item => new { item.ShopId, item.ReturnPeriodId, item.Id });
        builder.HasIndex(item => new { item.ShopId, item.ReturnPeriodId, item.CreatedAt });
        builder.HasIndex(item => item.ReversesAdjustmentId).IsUnique().HasFilter("reverses_adjustment_id IS NOT NULL");
        builder.HasIndex(item => new { item.ShopId, item.RcmDocumentId }).HasFilter("rcm_document_id IS NOT NULL");
        builder.Property(item => item.OffsetReference).HasMaxLength(Gstr3bAdjustment.MaxOffsetReferenceLength);
        builder.Property(item => item.Reason).IsRequired().HasMaxLength(Gstr3bAdjustment.MaxReasonLength);
        builder.Property(item => item.TaxableValue).HasPrecision(18, 2);
        builder.Property(item => item.Igst).HasPrecision(18, 2);
        builder.Property(item => item.Cgst).HasPrecision(18, 2);
        builder.Property(item => item.Sgst).HasPrecision(18, 2);
        builder.Property(item => item.Cess).HasPrecision(18, 2);
        builder.Ignore(item => item.Amounts);
        builder.Ignore(item => item.EffectiveAmounts);

        builder.HasOne<GstReturnPeriod>().WithMany()
            .HasForeignKey(item => new { item.ShopId, Id = item.ReturnPeriodId })
            .HasPrincipalKey(period => new { period.ShopId, period.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Gstr3bAdjustment>().WithMany()
            .HasForeignKey(item => new { item.ShopId, item.ReturnPeriodId, item.ReversesAdjustmentId })
            .HasPrincipalKey(item => new { item.ShopId, item.ReturnPeriodId, item.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
