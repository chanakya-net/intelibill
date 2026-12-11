using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOwnershipProposalLabelRecordConfiguration
    : IEntityTypeConfiguration<BillingOwnershipProposalLabelRecord>
{

    public void Configure(EntityTypeBuilder<BillingOwnershipProposalLabelRecord> builder)
    {
        builder.ToTable("billing_ownership_proposal_labels", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TransferId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingOwnershipProposalLabelRecord> builder)
    {
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OwnerReference)
            .HasColumnName("owner_reference")
            .HasColumnType("character varying(13)")
            .HasMaxLength(13)
            .IsRequired(true);
        builder
            .Property(record => record.OwnerDisplayName)
            .HasColumnName("owner_display_name")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(false);
    }
}
