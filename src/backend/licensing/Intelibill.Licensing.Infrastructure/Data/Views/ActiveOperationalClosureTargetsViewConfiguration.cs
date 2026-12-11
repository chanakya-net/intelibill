using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class ActiveOperationalClosureTargetsViewConfiguration : IEntityTypeConfiguration<ActiveOperationalClosureTargetsView>
{

    public void Configure(EntityTypeBuilder<ActiveOperationalClosureTargetsView> builder)
    {
        builder.HasNoKey().ToView("active_operational_closure_targets", "public");
        builder
            .Property(row => row.ClosureId)
            .HasColumnName("closure_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text");
        builder
            .Property(row => row.ConsentId)
            .HasColumnName("consent_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.WorkDigest)
            .HasColumnName("work_digest")
            .HasColumnType("text");
        builder
            .Property(row => row.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid");
    }
}
