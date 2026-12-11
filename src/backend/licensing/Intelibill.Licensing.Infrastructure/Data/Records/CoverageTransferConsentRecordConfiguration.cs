using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferConsentRecordConfiguration
    : IEntityTypeConfiguration<CoverageTransferConsentRecord>
{

    public void Configure(EntityTypeBuilder<CoverageTransferConsentRecord> builder)
    {
        builder.ToTable("coverage_transfer_consents", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageTransferConsentRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageTransferConsentRecord> builder)
    {
        builder
            .Property(record => record.ProposalRevision)
            .HasColumnName("proposal_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.TermsDigest)
            .HasColumnName("terms_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageTransferConsentRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SourceAccountId)
            .HasColumnName("source_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DestinationAccountId)
            .HasColumnName("destination_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Purpose)
            .HasColumnName("purpose")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageTransferConsentRecord> builder)
    {
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountName)
            .HasColumnName("account_name")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(false);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageTransferConsentRecord> builder)
    {
        builder
            .Property(record => record.MemberId)
            .HasColumnName("member_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AuthorityRevision)
            .HasColumnName("authority_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
