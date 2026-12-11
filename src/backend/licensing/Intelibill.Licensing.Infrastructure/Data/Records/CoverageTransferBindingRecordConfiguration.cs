using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferBindingRecordConfiguration
    : IEntityTypeConfiguration<CoverageTransferBindingRecord>
{

    public void Configure(EntityTypeBuilder<CoverageTransferBindingRecord> builder)
    {
        builder.ToTable("coverage_transfer_bindings", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TransferId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageTransferBindingRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageTransferBindingRecord> builder)
    {
        builder
            .Property(record => record.CutoverAt)
            .HasColumnName("cutover_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PaidThroughAt)
            .HasColumnName("paid_through_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageTransferBindingRecord> builder)
    {
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PredecessorId)
            .HasColumnName("predecessor_id")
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
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageTransferBindingRecord> builder)
    {
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SourceTermId)
            .HasColumnName("source_term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SlotOriginShopId)
            .HasColumnName("slot_origin_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerId)
            .HasColumnName("owner_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageTransferBindingRecord> builder)
    {
        builder
            .Property(record => record.MembershipId)
            .HasColumnName("membership_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AuthorityRevision)
            .HasColumnName("authority_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
