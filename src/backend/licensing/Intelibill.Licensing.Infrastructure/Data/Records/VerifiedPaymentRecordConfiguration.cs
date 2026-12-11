using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class VerifiedPaymentRecordConfiguration
    : IEntityTypeConfiguration<VerifiedPaymentRecord>
{

    public void Configure(EntityTypeBuilder<VerifiedPaymentRecord> builder)
    {
        builder.ToTable("verified_payments", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AttemptId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<VerifiedPaymentRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<VerifiedPaymentRecord> builder)
    {
        builder
            .Property(record => record.CaptureTimeBasis)
            .HasColumnName("capture_time_basis")
            .HasColumnType("text")
            .HasDefaultValueSql("'ProviderCapture'::text")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('PAY'::text)")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<VerifiedPaymentRecord> builder)
    {
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("character varying(40)")
            .HasMaxLength(40)
            .IsRequired(true);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<VerifiedPaymentRecord> builder)
    {
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("character varying(20)")
            .HasMaxLength(20)
            .IsRequired(true);
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.ProviderPaymentReference)
            .HasColumnName("provider_payment_reference")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Currency)
            .HasColumnName("currency")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<VerifiedPaymentRecord> builder)
    {
        builder
            .Property(record => record.CapturedAt)
            .HasColumnName("captured_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.VerifiedAt)
            .HasColumnName("verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
