using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class NotificationEmailEventRecordConfiguration
    : IEntityTypeConfiguration<NotificationEmailEventRecord>
{

    public void Configure(EntityTypeBuilder<NotificationEmailEventRecord> builder)
    {
        builder.ToTable("notification_email_events", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<NotificationEmailEventRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.DeliveryId)
            .HasColumnName("delivery_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Attempt)
            .HasColumnName("attempt")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
