using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class GatewayInboxEventRecordConfiguration
    : IEntityTypeConfiguration<GatewayInboxEventRecord>
{

    public void Configure(EntityTypeBuilder<GatewayInboxEventRecord> builder)
    {
        builder.ToTable("gateway_inbox_events", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.InboxId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<GatewayInboxEventRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<GatewayInboxEventRecord> builder)
    {
        builder
            .Property(record => record.InboxId)
            .HasColumnName("inbox_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<GatewayInboxEventRecord> builder)
    {
        builder
            .Property(record => record.ProviderEventId)
            .HasColumnName("provider_event_id")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderOrderReference)
            .HasColumnName("provider_order_reference")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(false);
        builder
            .Property(record => record.ProviderPaymentReference)
            .HasColumnName("provider_payment_reference")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(false);
        builder
            .Property(record => record.BodySha256)
            .HasColumnName("body_sha256")
            .HasColumnType("bytea")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<GatewayInboxEventRecord> builder)
    {
        builder
            .Property(record => record.ProtectedEvidence)
            .HasColumnName("protected_evidence")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.ReceivedAt)
            .HasColumnName("received_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
