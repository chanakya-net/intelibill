using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.HasKey(c => c.Id);

        builder.Property(c => c.ShopId)
            .IsRequired();

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(180);

        builder.Property(c => c.PhoneNumber)
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(c => c.Address)
            .HasMaxLength(320);

        builder.Property(c => c.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(c => c.Gstin)
            .HasMaxLength(Gstin.Length);

        builder.Property(c => c.Uin).HasMaxLength(Gstin.Length);

        builder.Property(c => c.StateCode)
            .HasMaxLength(2);

        builder.Property(c => c.RegistrationType)
            .HasConversion(
                type => type.ToString()!.ToUpperInvariant(),
                value => Enum.Parse<CustomerRegistrationType>(value, true))
            .HasMaxLength(16);

        builder.Property(c => c.CreditLimit)
            .IsRequired()
            .HasColumnType("numeric(10,2)")
            .HasDefaultValue(0m);

        // Every customer is created with an explicit policy, so the column has no default.
        builder.Property(c => c.CreditPolicyMode)
            .IsRequired();

        builder.Property(c => c.CreditTermsDays);

        builder.ToTable("customers", t =>
        {
            t.HasCheckConstraint("ck_customers_registration_type",
                "registration_type IN ('REGULAR', 'COMPOSITION', 'UNREGISTERED', 'UIN', 'SEZ')");
            t.HasCheckConstraint("ck_customers_registration_gstin",
                "CASE WHEN registration_type = 'UIN' THEN uin IS NOT NULL AND gstin IS NULL "
                + "ELSE uin IS NULL AND (registration_type IS NULL OR "
                + "(registration_type <> 'UNREGISTERED') = (gstin IS NOT NULL)) END");
            t.HasCheckConstraint("ck_customers_credit_policy_mode", "credit_policy_mode IN (1, 2)");
            t.HasCheckConstraint("ck_customers_credit_terms_days", "credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365");
        });

        builder.HasIndex(c => c.ShopId);
        builder.HasIndex(c => new { c.ShopId, c.IsActive });
        builder.HasIndex(c => new { c.ShopId, c.PhoneNumber });

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(c => c.ShopId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
