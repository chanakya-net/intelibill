using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PlanSwitchCreditAllocationRecordConfiguration
    : IEntityTypeConfiguration<PlanSwitchCreditAllocationRecord>
{

    public void Configure(EntityTypeBuilder<PlanSwitchCreditAllocationRecord> builder)
    {
        builder.ToTable("plan_switch_credit_allocations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ConfirmationId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PlanSwitchCreditAllocationRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ConfirmationId)
            .HasColumnName("confirmation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
