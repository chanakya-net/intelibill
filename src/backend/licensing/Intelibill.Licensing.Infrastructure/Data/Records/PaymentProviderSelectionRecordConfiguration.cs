using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentProviderSelectionRecordConfiguration
    : IEntityTypeConfiguration<PaymentProviderSelectionRecord>
{

    public void Configure(EntityTypeBuilder<PaymentProviderSelectionRecord> builder)
    {
        builder.ToTable("payment_provider_selections", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Revision);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentProviderSelectionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<PaymentProviderSelectionRecord> builder)
    {
        builder
            .Property(record => record.Receipt)
            .HasColumnName("receipt")
            .HasColumnType("jsonb")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<PaymentProviderSelectionRecord> builder)
    {
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ProfileId)
            .HasColumnName("profile_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.Pin)
            .HasColumnName("pin")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.PreviousPin)
            .HasColumnName("previous_pin")
            .HasColumnType("jsonb")
            .IsRequired(false);
        builder
            .Property(record => record.Provenance)
            .HasColumnName("provenance")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<PaymentProviderSelectionRecord> builder)
    {
        builder
            .Property(record => record.AdminId)
            .HasColumnName("admin_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.MfaVerifiedAt)
            .HasColumnName("mfa_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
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
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<PaymentProviderSelectionRecord> builder)
    {
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("character varying(255)")
            .HasMaxLength(255)
            .IsRequired(true);
        builder
            .Property(record => record.SelectedAt)
            .HasColumnName("selected_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
