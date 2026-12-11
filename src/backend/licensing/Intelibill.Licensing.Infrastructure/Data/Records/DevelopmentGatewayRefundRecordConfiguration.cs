using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewayRefundRecordConfiguration
    : IEntityTypeConfiguration<DevelopmentGatewayRefundRecord>
{

    public void Configure(EntityTypeBuilder<DevelopmentGatewayRefundRecord> builder)
    {
        builder.ToTable("development_gateway_refunds", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Reference);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DevelopmentGatewayRefundRecord> builder)
    {
        builder
            .Property(record => record.Reference)
            .HasColumnName("reference")
            .HasColumnType("text")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Receipt)
            .HasColumnName("receipt")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PaymentReference)
            .HasColumnName("payment_reference")
            .HasColumnType("text")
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
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
