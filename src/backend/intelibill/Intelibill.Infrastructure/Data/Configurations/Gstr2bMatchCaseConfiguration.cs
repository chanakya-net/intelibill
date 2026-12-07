using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class Gstr2bMatchCaseConfiguration : IEntityTypeConfiguration<Gstr2bMatchCase>
{
    public void Configure(EntityTypeBuilder<Gstr2bMatchCase> builder)
    {
        builder.ToTable("gstr2b_match_cases", ConfigureChecks);
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(item => item.ReturnPeriodValue).HasColumnName("return_period");
        builder.Property(item => item.DeferredToPeriod).HasConversion(Gstr2bDbFields.ReturnMonth);
        builder.Property(item => item.MatchKey).HasMaxLength(Gstr2bDocumentKey.MaxLength);
        builder.Property(item => item.SupplierGstin).HasMaxLength(Gstin.Length);
        builder.Property(item => item.ResolutionReason).HasMaxLength(Gstr2bMatchCase.MaxReasonLength);
        builder.Property(item => item.EvidenceHash).HasMaxLength(Gstr2bMatchCase.EvidenceHashLength);
        builder.Property(item => item.LinkedEvidenceHash).HasMaxLength(Gstr2bMatchCase.EvidenceHashLength);
        builder.HasAlternateKey(item => new { item.Id, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .HasName("ak_gstr2b_case_scope");
        builder.HasIndex(item => new { item.ShopId, item.RecipientGstin, item.ReturnPeriodValue, item.MatchKey })
            .IsUnique().HasDatabaseName("ux_gstr2b_case_key");
        builder.HasIndex(item => new { item.ShopId, item.RecipientGstin, item.ReturnPeriodValue, item.Status });
        ConfigureRelationships(builder);
    }

    private static void ConfigureChecks(TableBuilder<Gstr2bMatchCase> table)
    {
        table.HasCheckConstraint("ck_gstr2b_case_outcome", "opened_outcome BETWEEN 2 AND 6 AND current_outcome BETWEEN 1 AND 6");
        table.HasCheckConstraint("ck_gstr2b_case_resolution",
            "(status = 1 AND num_nonnulls(resolution, resolved_at, resolved_by) = 0) "
            + "OR (status = 2 AND resolution IN (1, 2, 3, 4, 6) AND num_nonnulls(resolution, resolved_at, resolved_by) = 3)");
        table.HasCheckConstraint("ck_gstr2b_case_link",
            "(COALESCE(resolution IN (1, 2), FALSE) AND num_nonnulls(linked_gstr2b_line_id, linked_supplier_bill_id, "
            + "linked_evidence_hash) = 3) OR (COALESCE(resolution NOT IN (1, 2), TRUE) "
            + "AND num_nonnulls(linked_gstr2b_line_id, linked_supplier_bill_id, linked_evidence_hash) = 0)");
        table.HasCheckConstraint("ck_gstr2b_case_deferred",
            "COALESCE(resolution = 4, FALSE) = (deferred_to_period IS NOT NULL) "
            + "AND (deferred_to_period IS NULL OR deferred_to_period > return_period)");
        table.HasCheckConstraint("ck_gstr2b_case_ineligible",
            "COALESCE(resolution = 3, FALSE) = (ineligibility_reason IS NOT NULL) "
            + "AND (ineligibility_reason IS NULL OR ineligibility_reason IN (1, 2, 3, 4, 9))");
        table.HasCheckConstraint("ck_gstr2b_case_month", Gstr2bDbFields.MonthCheck);
    }

    private static void ConfigureRelationships(EntityTypeBuilder<Gstr2bMatchCase> builder)
    {
        builder.HasOne<Shop>().WithMany().HasForeignKey(item => item.ShopId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Gstr2bLine>().WithMany()
            .HasPrincipalKey(line => new { line.Id, line.ShopId, line.RecipientGstin, line.ReturnPeriodValue })
            .HasForeignKey(item => new { item.Gstr2bLineId, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_case_line");
        builder.HasOne<Gstr2bLine>().WithMany()
            .HasPrincipalKey(line => new { line.Id, line.ShopId, line.RecipientGstin, line.ReturnPeriodValue })
            .HasForeignKey(item => new { item.LinkedGstr2bLineId, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_case_linked_line");
        builder.HasOne<SupplierBill>().WithMany()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(item => new { item.SupplierBillId, item.ShopId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_case_bill");
        builder.HasOne<SupplierBill>().WithMany()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(item => new { item.LinkedSupplierBillId, item.ShopId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_case_linked_bill");
    }
}
