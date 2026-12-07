using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class Gstr2bMatchConfiguration : IEntityTypeConfiguration<Gstr2bMatch>
{
    public void Configure(EntityTypeBuilder<Gstr2bMatch> builder)
    {
        builder.ToTable("gstr2b_matches", table =>
        {
            table.HasCheckConstraint("ck_gstr2b_match_outcome", "outcome BETWEEN 1 AND 6 AND differences BETWEEN 0 AND 511");
            table.HasCheckConstraint("ck_gstr2b_match_subject", "num_nonnulls(gstr2b_line_id, supplier_bill_id) > 0");
            table.HasCheckConstraint("ck_gstr2b_match_confirmed",
                "NOT is_user_confirmed OR (gstr2b_line_id IS NOT NULL AND supplier_bill_id IS NOT NULL)");
        });
        builder.HasKey(match => match.Id);
        builder.Property(match => match.Id).ValueGeneratedNever();
        builder.Property(match => match.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(match => match.ReturnPeriodValue).HasColumnName("return_period");
        builder.Property(match => match.MatchKey).HasMaxLength(Gstr2bDocumentKey.MaxLength);
        builder.Property(match => match.TaxableDifference).HasPrecision(18, 2);
        builder.Property(match => match.IgstDifference).HasPrecision(18, 2);
        builder.Property(match => match.CgstDifference).HasPrecision(18, 2);
        builder.Property(match => match.SgstDifference).HasPrecision(18, 2);
        builder.Property(match => match.CessDifference).HasPrecision(18, 2);

        builder.HasIndex(match => new { match.ImportId, match.Gstr2bLineId })
            .IsUnique().HasFilter("gstr2b_line_id IS NOT NULL").HasDatabaseName("ux_gstr2b_match_line");
        builder.HasIndex(match => new { match.ImportId, match.SupplierBillId })
            .IsUnique().HasFilter("supplier_bill_id IS NOT NULL").HasDatabaseName("ux_gstr2b_match_bill");
        builder.HasIndex(match => new { match.ImportId, match.Outcome, match.Id });

        builder.HasIndex(match => new { match.ShopId, match.RecipientGstin, match.ReturnPeriodValue, match.ImportId });
        builder.HasOne<Gstr2bImport>().WithMany()
            .HasPrincipalKey(item => new { item.Id, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .HasForeignKey(match => new { match.ImportId, match.ShopId, match.RecipientGstin, match.ReturnPeriodValue })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_match_import");
        builder.HasOne<Gstr2bLine>().WithMany()
            .HasPrincipalKey(line => new { line.Id, line.ImportId })
            .HasForeignKey(match => new { match.Gstr2bLineId, match.ImportId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_match_line");
        builder.HasOne<SupplierBill>().WithMany()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(match => new { match.SupplierBillId, match.ShopId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_match_bill");
    }
}
