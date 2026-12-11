using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionRecordConfiguration
    : IEntityTypeConfiguration<OperationalRestrictionRecord>
{

    public void Configure(EntityTypeBuilder<OperationalRestrictionRecord> builder)
    {
        builder.ToTable("operational_restrictions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalRestrictionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<OperationalRestrictionRecord> builder)
    {
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PayloadDigest)
            .HasColumnName("payload_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<OperationalRestrictionRecord> builder)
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
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.Version)
            .HasColumnName("version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Mode)
            .HasColumnName("mode")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<OperationalRestrictionRecord> builder)
    {
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.CustomerExplanation)
            .HasColumnName("customer_explanation")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.InternalReason)
            .HasColumnName("internal_reason")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReviewReference)
            .HasColumnName("review_reference")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<OperationalRestrictionRecord> builder)
    {
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
