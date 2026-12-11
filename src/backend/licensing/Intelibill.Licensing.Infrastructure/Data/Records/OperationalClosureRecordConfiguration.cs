using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureRecordConfiguration
    : IEntityTypeConfiguration<OperationalClosureRecord>
{

    public void Configure(EntityTypeBuilder<OperationalClosureRecord> builder)
    {
        builder.ToTable("operational_closures", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalClosureRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestDigest)
            .HasColumnName("request_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.FinancialTreatment)
            .HasColumnName("financial_treatment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
