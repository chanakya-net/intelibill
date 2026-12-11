using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewayPaymentRecordConfiguration
    : IEntityTypeConfiguration<DevelopmentGatewayPaymentRecord>
{

    public void Configure(EntityTypeBuilder<DevelopmentGatewayPaymentRecord> builder)
    {
        builder.ToTable("development_gateway_payments", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ProviderPaymentReference);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DevelopmentGatewayPaymentRecord> builder)
    {
        builder
            .Property(record => record.ProviderPaymentReference)
            .HasColumnName("provider_payment_reference")
            .HasColumnType("character varying(120)")
            .ValueGeneratedNever()
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.ProviderOrderReference)
            .HasColumnName("provider_order_reference")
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
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.CapturedAt)
            .HasColumnName("captured_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
