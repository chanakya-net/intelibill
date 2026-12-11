using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopAffiliationRequestRecordConfiguration
    : IEntityTypeConfiguration<ShopAffiliationRequestRecord>
{

    public void Configure(EntityTypeBuilder<ShopAffiliationRequestRecord> builder)
    {
        builder.ToTable("shop_affiliation_requests", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.RequestId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopAffiliationRequestRecord> builder)
    {
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountName)
            .HasColumnName("account_name")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequesterId)
            .HasColumnName("requester_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequesterRevision)
            .HasColumnName("requester_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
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
            .Property(record => record.ReviewedRefundPaidThrough)
            .HasColumnName("reviewed_refund_paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
