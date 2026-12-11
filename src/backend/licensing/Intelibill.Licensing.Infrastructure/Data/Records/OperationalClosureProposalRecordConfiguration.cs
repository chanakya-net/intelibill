using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureProposalRecordConfiguration
    : IEntityTypeConfiguration<OperationalClosureProposalRecord>
{

    public void Configure(EntityTypeBuilder<OperationalClosureProposalRecord> builder)
    {
        builder.ToTable("operational_closure_proposals", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalClosureProposalRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Ordinal)
            .HasColumnName("ordinal")
            .HasColumnType("bigint").UseIdentityAlwaysColumn()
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
            .Property(record => record.BillingRevision)
            .HasColumnName("billing_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.FinancialTreatment)
            .HasColumnName("financial_treatment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ScopeDigest)
            .HasColumnName("scope_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Scope)
            .HasColumnName("scope")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
