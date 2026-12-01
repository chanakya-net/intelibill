using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <inheritdoc />
public partial class PendingInvitationUsers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "pending_invitation_email",
            table: "users",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "pending_user_id",
            table: "shop_invitations",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_users_pending_invitation_email",
            table: "users",
            column: "pending_invitation_email",
            unique: true,
            filter: "pending_invitation_email IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_users_pending_invitation_state",
            table: "users",
            sql: "pending_invitation_email IS NULL OR (email IS NULL AND is_email_verified = FALSE AND phone_number IS NULL AND is_phone_verified = FALSE AND password_hash IS NULL AND is_login_enabled = FALSE AND requires_operator_recovery = FALSE)");

        migrationBuilder.CreateIndex(
            name: "ix_shop_invitations_pending_user_id",
            table: "shop_invitations",
            column: "pending_user_id",
            filter: "pending_user_id IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "fk_shop_invitations_users_pending_user_id",
            table: "shop_invitations",
            column: "pending_user_id",
            principalTable: "users",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_shop_invitations_users_pending_user_id",
            table: "shop_invitations");

        migrationBuilder.DropIndex(
            name: "ix_users_pending_invitation_email",
            table: "users");

        migrationBuilder.DropCheckConstraint(
            name: "ck_users_pending_invitation_state",
            table: "users");

        migrationBuilder.DropIndex(
            name: "ix_shop_invitations_pending_user_id",
            table: "shop_invitations");

        migrationBuilder.DropColumn(
            name: "pending_invitation_email",
            table: "users");

        migrationBuilder.DropColumn(
            name: "pending_user_id",
            table: "shop_invitations");
    }
}
