using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopAffiliationConsentEventRecordConfiguration
    : IEntityTypeConfiguration<ShopAffiliationConsentEventRecord>
{

    public void Configure(EntityTypeBuilder<ShopAffiliationConsentEventRecord> builder)
    {
        builder.ToTable("shop_affiliation_consent_events", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopAffiliationConsentEventRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ShopAffiliationConsentEventRecord> builder)
    {
        builder
            .Property(record => record.OwnerName)
            .HasColumnName("owner_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RequestExpiresAt)
            .HasColumnName("request_expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ShopAffiliationConsentEventRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ShopAffiliationConsentEventRecord> builder)
    {
        builder
            .Property(record => record.MembershipId)
            .HasColumnName("membership_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AuthorityVersion)
            .HasColumnName("authority_version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ShopAffiliationConsentEventRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
