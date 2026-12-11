using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentProviderBindingRecordConfiguration
    : IEntityTypeConfiguration<PaymentProviderBindingRecord>
{

    public void Configure(EntityTypeBuilder<PaymentProviderBindingRecord> builder)
    {
        builder.ToTable("payment_provider_bindings", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Pin);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentProviderBindingRecord> builder)
    {
        builder
            .Property(record => record.Pin)
            .HasColumnName("pin")
            .HasColumnType("jsonb")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ProfileId)
            .HasColumnName("profile_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.CredentialReference)
            .HasColumnName("credential_reference")
            .HasColumnType("character varying(512)")
            .HasMaxLength(512)
            .IsRequired(false);
        builder
            .Property(record => record.WebhookReference)
            .HasColumnName("webhook_reference")
            .HasColumnType("character varying(512)")
            .HasMaxLength(512)
            .IsRequired(false);
        builder
            .Property(record => record.RegisteredAt)
            .HasColumnName("registered_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Provenance)
            .HasColumnName("provenance")
            .HasColumnType("text")
            .HasDefaultValueSql("'PlatformOwner'::text")
            .ValueGeneratedNever()
            .IsRequired(true);
    }
}
