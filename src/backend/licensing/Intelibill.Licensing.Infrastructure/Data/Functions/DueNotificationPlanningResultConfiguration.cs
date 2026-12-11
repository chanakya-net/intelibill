using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class DueNotificationPlanningResultConfiguration
    : IEntityTypeConfiguration<DueNotificationPlanningResult>
{

    public void Configure(EntityTypeBuilder<DueNotificationPlanningResult> builder)
    {
        builder.HasNoKey().ToFunction("due_notification_planning");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DueNotificationPlanningResult> builder)
    {
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
    }
}
