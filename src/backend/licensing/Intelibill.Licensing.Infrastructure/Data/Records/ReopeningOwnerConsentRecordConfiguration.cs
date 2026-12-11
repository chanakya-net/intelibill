using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ReopeningOwnerConsentRecordConfiguration
    : IEntityTypeConfiguration<ReopeningOwnerConsentRecord>
{

    public void Configure(EntityTypeBuilder<ReopeningOwnerConsentRecord> builder)
    {
        builder.ToTable("reopening_owner_consents", table => table.ExcludeFromMigrations());
        builder.HasKey(
                record => new { record.ClosureId, record.ShopId, record.ActorId, record.MembershipId, record.OwnerVersion });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ReopeningOwnerConsentRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ReopeningOwnerConsentRecord> builder)
    {
        builder
            .Property(record => record.ClosureId)
            .HasColumnName("closure_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationId)
            .HasColumnName("affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MembershipId)
            .HasColumnName("membership_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ReopeningOwnerConsentRecord> builder)
    {
        builder
            .Property(record => record.OwnerVersion)
            .HasColumnName("owner_version")
            .HasColumnType("bigint")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DisplayName)
            .HasColumnName("display_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ConsentedAt)
            .HasColumnName("consented_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ReopeningOwnerConsentRecord> builder)
    {
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('CNS'::text)")
            .IsRequired(true);
    }
}
