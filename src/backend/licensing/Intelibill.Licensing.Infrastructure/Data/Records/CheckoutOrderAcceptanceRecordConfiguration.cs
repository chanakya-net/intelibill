using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutOrderAcceptanceRecordConfiguration
    : IEntityTypeConfiguration<CheckoutOrderAcceptanceRecord>
{

    public void Configure(EntityTypeBuilder<CheckoutOrderAcceptanceRecord> builder)
    {
        builder.ToTable("checkout_order_acceptances", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CheckoutOrderAcceptanceRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CheckoutOrderAcceptanceRecord> builder)
    {
        builder
            .Property(record => record.AcceptedAt)
            .HasColumnName("accepted_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CheckoutOrderAcceptanceRecord> builder)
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
            .Property(record => record.MembershipRevision)
            .HasColumnName("membership_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CheckoutOrderAcceptanceRecord> builder)
    {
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
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.QuoteRevision)
            .HasColumnName("quote_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.SnapshotHash)
            .HasColumnName("snapshot_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CheckoutOrderAcceptanceRecord> builder)
    {
        builder
            .Property(record => record.CustomerTermsVersion)
            .HasColumnName("customer_terms_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RefundPolicyVersion)
            .HasColumnName("refund_policy_version")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
