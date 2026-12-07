using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class Gstr2bMatchCaseEventConfiguration : IEntityTypeConfiguration<Gstr2bMatchCaseEvent>
{
    public void Configure(EntityTypeBuilder<Gstr2bMatchCaseEvent> builder)
    {
        builder.ToTable("gstr2b_match_case_events", table =>
        {
            table.HasCheckConstraint("ck_gstr2b_case_event_enums",
                "action BETWEEN 1 AND 7 AND from_status IN (1, 2) AND to_status IN (1, 2)");
        });

        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(item => item.ReturnPeriodValue).HasColumnName("return_period");
        builder.Property(item => item.Reason).HasMaxLength(Gstr2bMatchCase.MaxReasonLength);
        builder.Property(item => item.OperationKey).HasMaxLength(80);
        builder.HasIndex(item => new { item.ShopId, item.CaseId, item.OccurredAt });

        builder.HasOne<Gstr2bMatchCase>().WithMany()
            .HasPrincipalKey(item => new { item.Id, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .HasForeignKey(item => new { item.CaseId, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_event_case");
        builder.HasOne<Gstr2bLine>().WithMany()
            .HasPrincipalKey(line => new { line.Id, line.ShopId, line.RecipientGstin, line.ReturnPeriodValue })
            .HasForeignKey(item => new { item.LinkedGstr2bLineId, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_event_line");
        builder.HasOne<SupplierBill>().WithMany()
            .HasPrincipalKey(bill => new { bill.Id, bill.ShopId })
            .HasForeignKey(item => new { item.LinkedSupplierBillId, item.ShopId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_gstr2b_event_bill");
    }
}
