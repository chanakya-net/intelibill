using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class PendingShopTrialConsentsResultConfiguration
    : IEntityTypeConfiguration<PendingShopTrialConsentsResult>
{

    public void Configure(EntityTypeBuilder<PendingShopTrialConsentsResult> builder)
    {
        builder.HasNoKey().ToFunction("pending_shop_trial_consents");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PendingShopTrialConsentsResult> builder)
    {
        builder
            .Property(row => row.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Payload)
            .HasColumnName("payload")
            .HasColumnType("text");
    }
}
