using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class BillingMemberDescriptorsResultConfiguration
    : IEntityTypeConfiguration<BillingMemberDescriptorsResult>
{

    public void Configure(EntityTypeBuilder<BillingMemberDescriptorsResult> builder)
    {
        builder.HasNoKey().ToFunction("billing_member_descriptors");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingMemberDescriptorsResult> builder)
    {
        builder
            .Property(row => row.MemberId)
            .HasColumnName("member_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Role)
            .HasColumnName("role")
            .HasColumnType("integer");
        builder
            .Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("integer");
        builder
            .Property(row => row.IsCurrent)
            .HasColumnName("is_current")
            .HasColumnType("boolean");
        builder
            .Property(row => row.Reference)
            .HasColumnName("reference")
            .HasColumnType("text");
        builder
            .Property(row => row.DisplayName)
            .HasColumnName("display_name")
            .HasColumnType("text");
    }
}
