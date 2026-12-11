using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ExceptionFenceInspectResultConfiguration
    : IEntityTypeConfiguration<ExceptionFenceInspectResult>
{

    public void Configure(EntityTypeBuilder<ExceptionFenceInspectResult> builder)
    {
        builder.HasNoKey().ToFunction("exception_fence_inspect");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ExceptionFenceInspectResult> builder)
    {
        builder
            .Property(row => row.OutgoingBound)
            .HasColumnName("outgoing_bound")
            .HasColumnType("boolean");
        builder
            .Property(row => row.IncomingBound)
            .HasColumnName("incoming_bound")
            .HasColumnType("boolean");
        builder
            .Property(row => row.OutgoingConsentValid)
            .HasColumnName("outgoing_consent_valid")
            .HasColumnType("boolean");
        builder
            .Property(row => row.IncomingConsentValid)
            .HasColumnName("incoming_consent_valid")
            .HasColumnType("boolean");
        builder
            .Property(row => row.IncomingActiveMembers)
            .HasColumnName("incoming_active_members")
            .HasColumnType("integer");
        builder
            .Property(row => row.OutgoingPermitCount)
            .HasColumnName("outgoing_permit_count")
            .HasColumnType("integer");
        builder
            .Property(row => row.MaxPermitValidUntil)
            .HasColumnName("max_permit_valid_until")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.PermitDigest)
            .HasColumnName("permit_digest")
            .HasColumnType("text");
        builder
            .Property(row => row.FenceHash)
            .HasColumnName("fence_hash")
            .HasColumnType("text");
    }
}
