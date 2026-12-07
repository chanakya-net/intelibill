using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class Gstr2bLineConfiguration : IEntityTypeConfiguration<Gstr2bLine>
{
    public void Configure(EntityTypeBuilder<Gstr2bLine> builder)
    {
        builder.ToTable("gstr2b_lines", table =>
        {
            table.HasCheckConstraint("ck_gstr2b_line_enums",
                "section BETWEEN 1 AND 8 AND document_kind BETWEEN 1 AND 5 AND itc_availability BETWEEN 1 AND 6");
            table.HasCheckConstraint("ck_gstr2b_line_amounts",
                "document_value >= 0 AND taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst >= 0 AND cess >= 0");
            table.HasCheckConstraint("ck_gstr2b_line_trade", "(section <= 4) = (match_key IS NOT NULL)");
        });
        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();
        builder.Property(line => line.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(line => line.ReturnPeriodValue).HasColumnName("return_period");
        builder.Property(line => line.SupplierGstin).HasMaxLength(Gstin.Length);
        builder.Property(line => line.SupplierTradeName).HasMaxLength(200);
        builder.Property(line => line.SupplierFilingPeriod).HasMaxLength(6);
        builder.Property(line => line.DocumentNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(line => line.OriginalDocumentNumber).HasMaxLength(SupplierDocumentNumber.MaxLength);
        builder.Property(line => line.MatchKey).HasMaxLength(Gstr2bDocumentKey.MaxLength);
        builder.Property(line => line.PlaceOfSupplyStateCode).HasMaxLength(2);
        builder.Property(line => line.ItcUnavailableReason).HasMaxLength(100);
        builder.Property(line => line.SourceType).HasMaxLength(40);
        builder.Property(line => line.Irn).HasMaxLength(64);
        builder.Property(line => line.DocumentValue).HasPrecision(18, 2);
        builder.Property(line => line.TaxableValue).HasPrecision(18, 2);
        builder.Property(line => line.Igst).HasPrecision(18, 2);
        builder.Property(line => line.Cgst).HasPrecision(18, 2);
        builder.Property(line => line.Sgst).HasPrecision(18, 2);
        builder.Property(line => line.Cess).HasPrecision(18, 2);

        builder.HasAlternateKey(line => new { line.Id, line.ShopId, line.RecipientGstin, line.ReturnPeriodValue })
            .HasName("ak_gstr2b_line_scope");
        builder.HasAlternateKey(line => new { line.Id, line.ImportId })
            .HasName("ak_gstr2b_line_import");
        builder.HasIndex(line => new { line.ImportId, line.MatchKey });
        builder.HasIndex(line => new { line.ShopId, line.RecipientGstin, line.ReturnPeriodValue, line.ImportId });
        builder.HasOne<Gstr2bImport>().WithMany()
            .HasPrincipalKey(item => new { item.Id, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .HasForeignKey(line => new { line.ImportId, line.ShopId, line.RecipientGstin, line.ReturnPeriodValue })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_line_import");
    }
}
