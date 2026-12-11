using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureConsentNoticeRecordConfiguration
    : IEntityTypeConfiguration<OperationalClosureConsentNoticeRecord>
{

    public void Configure(EntityTypeBuilder<OperationalClosureConsentNoticeRecord> builder)
    {
        builder.ToTable("operational_closure_consent_notices", table => table.ExcludeFromMigrations());
        // Delivery notices have no unique key in the existing schema; they are read-only projections.
        builder.HasNoKey();
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalClosureConsentNoticeRecord> builder)
    {
        builder
            .Property(record => record.ProposalId)
            .HasColumnName("proposal_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
