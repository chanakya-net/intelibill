using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class EffectiveNotificationJobsViewConfiguration : IEntityTypeConfiguration<EffectiveNotificationJobsView>
{

    public void Configure(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        ConfigureFields1(builder);
        ConfigureFields2(builder);
        ConfigureFields3(builder);
        ConfigureFields4(builder);
        ConfigureFields5(builder);
        ConfigureFields6(builder);
    }

    private static void ConfigureFields1(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        builder.HasNoKey().ToView("effective_notification_jobs", "public");
        builder
            .Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ScopeKind)
            .HasColumnName("scope_kind")
            .HasColumnType("text");
        builder
            .Property(row => row.ScopeId)
            .HasColumnName("scope_id")
            .HasColumnType("uuid");
    }

    private static void ConfigureFields2(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        builder
            .Property(row => row.RecipientKey)
            .HasColumnName("recipient_key")
            .HasColumnType("text");
        builder
            .Property(row => row.RecipientUserId)
            .HasColumnName("recipient_user_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ContactId)
            .HasColumnName("contact_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Audience)
            .HasColumnName("audience")
            .HasColumnType("text");
        builder
            .Property(row => row.Purpose)
            .HasColumnName("purpose")
            .HasColumnType("text");
    }

    private static void ConfigureFields3(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        builder
            .Property(row => row.SourceKind)
            .HasColumnName("source_kind")
            .HasColumnType("text");
        builder
            .Property(row => row.SourceId)
            .HasColumnName("source_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.SourceRevision)
            .HasColumnName("source_revision")
            .HasColumnType("text");
        builder
            .Property(row => row.Threshold)
            .HasColumnName("threshold")
            .HasColumnType("text");
        builder
            .Property(row => row.DueAt)
            .HasColumnName("due_at")
            .HasColumnType("timestamp with time zone");
    }

    private static void ConfigureFields4(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        builder
            .Property(row => row.EffectiveDeadlineAt)
            .HasColumnName("effective_deadline_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.TimeZone)
            .HasColumnName("time_zone")
            .HasColumnType("text");
        builder
            .Property(row => row.Locale)
            .HasColumnName("locale")
            .HasColumnType("text");
        builder.PrimitiveCollection(row => row.AllowedChannels)
            .HasColumnName("allowed_channels")
            .HasColumnType("text[]");
        builder
            .Property(row => row.Status)
            .HasColumnName("status")
            .HasColumnType("text");
    }

    private static void ConfigureFields5(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        builder
            .Property(row => row.TemplateKey)
            .HasColumnName("template_key")
            .HasColumnType("text");
        builder
            .Property(row => row.TemplateArguments)
            .HasColumnName("template_arguments")
            .HasColumnType("jsonb");
        builder
            .Property(row => row.DestinationHint)
            .HasColumnName("destination_hint")
            .HasColumnType("text");
        builder
            .Property(row => row.DestinationHash)
            .HasColumnName("destination_hash")
            .HasColumnType("bytea");
        builder
            .Property(row => row.ProtectedDestination)
            .HasColumnName("protected_destination")
            .HasColumnType("text");
    }

    private static void ConfigureFields6(EntityTypeBuilder<EffectiveNotificationJobsView> builder)
    {
        builder
            .Property(row => row.PlannedAt)
            .HasColumnName("planned_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone");
    }
}
