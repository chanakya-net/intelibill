using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopTrialReceiptRecordConfiguration
    : IEntityTypeConfiguration<ShopTrialReceiptRecord>
{

    public void Configure(EntityTypeBuilder<ShopTrialReceiptRecord> builder)
    {
        builder.ToTable("shop_trial_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopTrialReceiptRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("character varying(40)")
            .HasMaxLength(40)
            .IsRequired(false);
    }
}
