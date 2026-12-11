using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class PendingShopAffiliationDecisionsResultConfiguration
    : IEntityTypeConfiguration<PendingShopAffiliationDecisionsResult>
{

    public void Configure(EntityTypeBuilder<PendingShopAffiliationDecisionsResult> builder)
    {
        builder.HasNoKey().ToFunction("pending_shop_affiliation_decisions");
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PendingShopAffiliationDecisionsResult> builder)
    {
        builder
            .Property(row => row.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid");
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
    }

    private static void ConfigureColumns2(EntityTypeBuilder<PendingShopAffiliationDecisionsResult> builder)
    {
        builder
            .Property(row => row.AcceptedAt)
            .HasColumnName("accepted_at")
            .HasColumnType("timestamp with time zone");
    }
}
