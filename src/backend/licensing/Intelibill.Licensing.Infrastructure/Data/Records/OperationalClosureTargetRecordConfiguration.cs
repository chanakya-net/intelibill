using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureTargetRecordConfiguration
    : IEntityTypeConfiguration<OperationalClosureTargetRecord>
{

    public void Configure(EntityTypeBuilder<OperationalClosureTargetRecord> builder)
    {
        builder.ToTable("operational_closure_targets", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.ClosureId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalClosureTargetRecord> builder)
    {
        builder
            .Property(record => record.ClosureId)
            .HasColumnName("closure_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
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
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ConsentId)
            .HasColumnName("consent_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.WorkDigest)
            .HasColumnName("work_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
