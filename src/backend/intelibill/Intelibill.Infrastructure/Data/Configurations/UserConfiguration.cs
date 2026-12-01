using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", t => t.HasCheckConstraint(
            "ck_users_pending_invitation_state",
            "pending_invitation_email IS NULL OR ("
            + "email IS NULL "
            + "AND is_email_verified = FALSE "
            + "AND phone_number IS NULL "
            + "AND is_phone_verified = FALSE "
            + "AND password_hash IS NULL "
            + "AND is_login_enabled = FALSE "
            + "AND requires_operator_recovery = FALSE)"));

        builder.HasKey(u => u.Id);
        builder.Property(u => u.SecurityVersion).IsConcurrencyToken();

        builder.Property(u => u.Email)
            .HasMaxLength(256);

        builder.HasIndex(u => u.Email)
            .IsUnique()
            .HasFilter("email IS NOT NULL");

        builder.Property(u => u.PendingInvitationEmail)
            .HasMaxLength(256);

        builder.HasIndex(u => u.PendingInvitationEmail)
            .IsUnique()
            .HasFilter("pending_invitation_email IS NOT NULL");

        builder.Property(u => u.PhoneNumber)
            .HasMaxLength(32);

        builder.HasIndex(u => u.PhoneNumber)
            .IsUnique()
            .HasFilter("phone_number IS NOT NULL");

        builder.Property(u => u.PasswordHash)
            .HasMaxLength(256);

        builder.Property(u => u.FirstName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(u => u.LastName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(u => u.Language)
            .IsRequired()
            .HasMaxLength(10)
            .HasDefaultValue("en-IN");

        builder.Property(u => u.IsPhoneVerified)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(u => u.IsLoginEnabled)
            .IsRequired()
            .HasDefaultValue(true);

        builder.HasMany(u => u.ShopMemberships)
            .WithOne(sm => sm.User)
            .HasForeignKey(sm => sm.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
