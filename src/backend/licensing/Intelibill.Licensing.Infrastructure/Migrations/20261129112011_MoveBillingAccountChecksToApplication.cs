using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the billing account, entitlement head and recovery enrollment checks. <c>BillingAccount.Create</c> and the
/// account store write the account with its only owner in one transaction; removal refuses the owner and ownership
/// transfer commits only when the owner change succeeds, all under the billing-account lock. Invitation acceptance
/// moves revision 1 to 2 and writes the manager row it names from the same values. Every entitlement head writer
/// advances <c>revision = revision + 1</c> in one statement. Bootstrap resume refuses an owner with a recovery record
/// and recovery issues only recovery enrollment credentials. The evidence triggers
/// <c>refuse_billing_account_evidence_loss</c> and <c>retain_entitlement_evidence</c> stay.
/// </summary>
public partial class MoveBillingAccountChecksToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER billing_account_owner_required ON public.billing_accounts;
            DROP TRIGGER billing_member_owner_required ON public.billing_account_members;
            DROP TRIGGER billing_invitation_grant_complete ON public.billing_account_invitations;
            DROP TRIGGER billing_invitation_transition ON public.billing_account_invitations;
            DROP TRIGGER guard_source_account_revision ON public.entitlement_account_heads;
            DROP TRIGGER guard_source_shop_revision ON public.entitlement_shop_heads;
            DROP TRIGGER enrollment_requires_recovery_proof ON public.bootstrap_enrollment_credentials;
            DROP FUNCTION public.check_billing_active_owner();
            DROP FUNCTION public.check_billing_invitation_grant();
            DROP FUNCTION public.guard_billing_invitation_transition();
            DROP FUNCTION public.guard_entitlement_source_revision();
            DROP FUNCTION public.require_recovery_enrollment();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
