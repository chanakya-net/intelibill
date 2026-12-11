using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class LockBillingRemovalTargetResultConfiguration
    : IEntityTypeConfiguration<LockBillingRemovalTargetResult>
{

    public void Configure(EntityTypeBuilder<LockBillingRemovalTargetResult> builder)
    {
        builder.HasNoKey().ToFunction("lock_billing_removal_target");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<LockBillingRemovalTargetResult> builder)
    {
        builder
            .Property(row => row.Role)
            .HasColumnName("role")
            .HasColumnType("integer");
        builder
            .Property(row => row.Status)
            .HasColumnName("status")
            .HasColumnType("integer");
        builder
            .Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("integer");
    }
}
