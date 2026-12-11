using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewaySessionRecordConfiguration
    : IEntityTypeConfiguration<DevelopmentGatewaySessionRecord>
{

    public void Configure(EntityTypeBuilder<DevelopmentGatewaySessionRecord> builder)
    {
        builder.ToTable("development_gateway_sessions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ProviderOrderReference);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DevelopmentGatewaySessionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<DevelopmentGatewaySessionRecord> builder)
    {
        builder
            .Property(record => record.ProviderOrderReference)
            .HasColumnName("provider_order_reference")
            .HasColumnType("character varying(120)")
            .ValueGeneratedNever()
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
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

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<DevelopmentGatewaySessionRecord> builder)
    {
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("character varying(80)")
            .HasDefaultValueSql("'local-simulator'::character varying")
            .ValueGeneratedNever()
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("character varying(20)")
            .HasDefaultValueSql("'Development'::character varying")
            .ValueGeneratedNever()
            .HasMaxLength(20)
            .IsRequired(true);
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("character varying(80)")
            .HasDefaultValueSql("'development-simulator/1'::character varying")
            .ValueGeneratedNever()
            .HasMaxLength(80)
            .IsRequired(true);
    }
}
