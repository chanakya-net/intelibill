using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutOrderRecordConfiguration
    : IEntityTypeConfiguration<CheckoutOrderRecord>
{

    public void Configure(EntityTypeBuilder<CheckoutOrderRecord> builder)
    {
        builder.ToTable("checkout_orders", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CheckoutOrderRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CheckoutOrderRecord> builder)
    {
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Snapshot)
            .HasColumnName("snapshot")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('ORD'::text)")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CheckoutOrderRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CheckoutOrderRecord> builder)
    {
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.QuoteRevision)
            .HasColumnName("quote_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ShopCount)
            .HasColumnName("shop_count")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CheckoutOrderRecord> builder)
    {
        builder
            .Property(record => record.ShopHash)
            .HasColumnName("shop_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SnapshotHash)
            .HasColumnName("snapshot_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
