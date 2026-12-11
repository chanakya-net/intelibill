using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class ActiveOperationalRestrictionsViewConfiguration : IEntityTypeConfiguration<ActiveOperationalRestrictionsView>
{

    public void Configure(EntityTypeBuilder<ActiveOperationalRestrictionsView> builder)
    {
        builder.HasNoKey().ToView("active_operational_restrictions", "public");
        builder
            .Property(row => row.Id)
            .HasColumnName("id")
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
            .Property(row => row.Version)
            .HasColumnName("version")
            .HasColumnType("bigint");
        builder
            .Property(row => row.Mode)
            .HasColumnName("mode")
            .HasColumnType("text");
        builder
            .Property(row => row.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.CustomerExplanation)
            .HasColumnName("customer_explanation")
            .HasColumnType("text");
        builder
            .Property(row => row.InternalReason)
            .HasColumnName("internal_reason")
            .HasColumnType("text");
        builder
            .Property(row => row.ReviewReference)
            .HasColumnName("review_reference")
            .HasColumnType("text");
        builder
            .Property(row => row.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid");
        builder
            .Property(row => row.PayloadDigest)
            .HasColumnName("payload_digest")
            .HasColumnType("text");
    }
}
