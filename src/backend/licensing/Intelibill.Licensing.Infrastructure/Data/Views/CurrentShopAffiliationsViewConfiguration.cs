using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class CurrentShopAffiliationsViewConfiguration : IEntityTypeConfiguration<CurrentShopAffiliationsView>
{

    public void Configure(EntityTypeBuilder<CurrentShopAffiliationsView> builder)
    {
        builder.HasNoKey().ToView("current_shop_affiliations", "public");
        builder
            .Property(row => row.RequestId)
            .HasColumnName("request_id")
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
            .Property(row => row.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.MembershipId)
            .HasColumnName("membership_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AuthorityVersion)
            .HasColumnName("authority_version")
            .HasColumnType("bigint");
        builder
            .Property(row => row.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text");
        builder
            .Property(row => row.OwnerName)
            .HasColumnName("owner_name")
            .HasColumnType("text");
        builder
            .Property(row => row.AcceptedAt)
            .HasColumnName("accepted_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.CoverageEndsAt)
            .HasColumnName("coverage_ends_at")
            .HasColumnType("timestamp with time zone");
    }
}
