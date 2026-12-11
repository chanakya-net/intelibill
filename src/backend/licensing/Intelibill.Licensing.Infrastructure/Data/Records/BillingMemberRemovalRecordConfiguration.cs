using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingMemberRemovalRecordConfiguration
    : IEntityTypeConfiguration<BillingMemberRemovalRecord>
{

    public void Configure(EntityTypeBuilder<BillingMemberRemovalRecord> builder)
    {
        builder.ToTable("billing_member_removals", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ActorId, record.OperationKey });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingMemberRemovalRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<BillingMemberRemovalRecord> builder)
    {
        builder
            .Property(record => record.BeforeStatus)
            .HasColumnName("before_status")
            .HasColumnType("integer")
            .HasDefaultValueSql("1")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AfterStatus)
            .HasColumnName("after_status")
            .HasColumnType("integer")
            .HasDefaultValueSql("2")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.BeforeRevision)
            .HasColumnName("before_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.AfterRevision)
            .HasColumnName("after_revision")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<BillingMemberRemovalRecord> builder)
    {
        builder
            .Property(record => record.Version)
            .HasColumnName("version")
            .HasColumnType("integer")
            .HasDefaultValueSql("1")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.MemberId)
            .HasColumnName("member_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ActorRevision)
            .HasColumnName("actor_revision")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<BillingMemberRemovalRecord> builder)
    {
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RemovedAt)
            .HasColumnName("removed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<BillingMemberRemovalRecord> builder)
    {
        builder
            .Property(record => record.BeforeRole)
            .HasColumnName("before_role")
            .HasColumnType("integer")
            .HasDefaultValueSql("2")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AfterRole)
            .HasColumnName("after_role")
            .HasColumnType("integer")
            .HasDefaultValueSql("2")
            .ValueGeneratedNever()
            .IsRequired(true);
    }
}
