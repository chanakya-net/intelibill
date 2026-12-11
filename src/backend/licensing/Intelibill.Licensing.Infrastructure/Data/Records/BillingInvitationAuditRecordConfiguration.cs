using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingInvitationAuditRecordConfiguration
    : IEntityTypeConfiguration<BillingInvitationAuditRecord>
{

    public void Configure(EntityTypeBuilder<BillingInvitationAuditRecord> builder)
    {
        builder.ToTable("billing_invitation_audit", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.InvitationId, record.InvitationRevision });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingInvitationAuditRecord> builder)
    {
        builder
            .Property(record => record.InvitationId)
            .HasColumnName("invitation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Version)
            .HasColumnName("version")
            .HasColumnType("integer")
            .HasDefaultValueSql("1")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OccurredAt)
            .HasColumnName("occurred_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Action)
            .HasColumnName("action")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.InvitationRevision)
            .HasColumnName("invitation_revision")
            .HasColumnType("integer")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.MemberId)
            .HasColumnName("member_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
