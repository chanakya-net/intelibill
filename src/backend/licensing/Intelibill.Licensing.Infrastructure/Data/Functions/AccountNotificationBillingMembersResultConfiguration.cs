using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class AccountNotificationBillingMembersResultConfiguration
    : IEntityTypeConfiguration<AccountNotificationBillingMembersResult>
{

    public void Configure(EntityTypeBuilder<AccountNotificationBillingMembersResult> builder)
    {
        builder.HasNoKey().ToFunction("account_notification_billing_members");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<AccountNotificationBillingMembersResult> builder)
    {
        builder
            .Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.MerchantUserId)
            .HasColumnName("merchant_user_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Role)
            .HasColumnName("role")
            .HasColumnType("integer");
        builder
            .Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("integer");
    }
}
