using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopClosureConsentRecordConfiguration
    : IEntityTypeConfiguration<ShopClosureConsentRecord>
{

    public void Configure(EntityTypeBuilder<ShopClosureConsentRecord> builder)
    {
        builder.ToTable("shop_closure_consents", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopClosureConsentRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ShopClosureConsentRecord> builder)
    {
        builder
            .Property(record => record.WorkDigest)
            .HasColumnName("work_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Evidence)
            .HasColumnName("evidence")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ShopClosureConsentRecord> builder)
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
            .Property(record => record.AffiliationId)
            .HasColumnName("affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ProposalId)
            .HasColumnName("proposal_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ShopClosureConsentRecord> builder)
    {
        builder
            .Property(record => record.IsAccountClosure)
            .HasColumnName("is_account_closure")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MembershipId)
            .HasColumnName("membership_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerVersion)
            .HasColumnName("owner_version")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ShopClosureConsentRecord> builder)
    {
        builder
            .Property(record => record.ClosureVersion)
            .HasColumnName("closure_version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ScopeDigest)
            .HasColumnName("scope_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
