using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaidSlotHandoffRecordConfiguration
    : IEntityTypeConfiguration<PaidSlotHandoffRecord>
{

    public void Configure(EntityTypeBuilder<PaidSlotHandoffRecord> builder)
    {
        builder.ToTable("paid_slot_handoffs", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.HandoffId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaidSlotHandoffRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<PaidSlotHandoffRecord> builder)
    {
        builder
            .Property(record => record.PreviousStartsAt)
            .HasColumnName("previous_starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.CutoverAt)
            .HasColumnName("cutover_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.OriginalEndsAt)
            .HasColumnName("original_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.CourtesyGrantId)
            .HasColumnName("courtesy_grant_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.CourtesyTermId)
            .HasColumnName("courtesy_term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.CourtesyStartsAt)
            .HasColumnName("courtesy_starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ConsumeReceiptEvent)
            .HasColumnName("consume_receipt_event")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<PaidSlotHandoffRecord> builder)
    {
        builder
            .Property(record => record.HandoffId)
            .HasColumnName("handoff_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ExceptionId)
            .HasColumnName("exception_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<PaidSlotHandoffRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SlotOriginShopId)
            .HasColumnName("slot_origin_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SlotGeneration)
            .HasColumnName("slot_generation")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.OutgoingShopId)
            .HasColumnName("outgoing_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OutgoingAffiliationId)
            .HasColumnName("outgoing_affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<PaidSlotHandoffRecord> builder)
    {
        builder
            .Property(record => record.IncomingShopId)
            .HasColumnName("incoming_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.IncomingAffiliationId)
            .HasColumnName("incoming_affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
