using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class NotificationChannelAdditionRecordConfiguration
    : IEntityTypeConfiguration<NotificationChannelAdditionRecord>
{

    public void Configure(EntityTypeBuilder<NotificationChannelAdditionRecord> builder)
    {
        builder.ToTable("notification_channel_additions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.JobId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<NotificationChannelAdditionRecord> builder)
    {
        builder
            .Property(record => record.JobId)
            .HasColumnName("job_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Channel)
            .HasColumnName("channel")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecipientUserId)
            .HasColumnName("recipient_user_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AuthorityRevision)
            .HasColumnName("authority_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.DestinationHash)
            .HasColumnName("destination_hash")
            .HasColumnType("bytea")
            .IsRequired(false);
        builder
            .Property(record => record.ProtectedDestination)
            .HasColumnName("protected_destination")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.DestinationHint)
            .HasColumnName("destination_hint")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
