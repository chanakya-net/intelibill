using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Infrastructure.Migrations;

/// <summary>
/// Drops the licence projection and offline permit triggers whose rules now live in C#: the reconciliation
/// schedule (<c>MerchantEntitlementDelivery</c>), shop affiliation consent (<c>ShopAffiliationConsentStore</c>),
/// one-time enforcement activation (<c>ShopLicenseState.ActivateEnforcement</c>), head revisions and stamp
/// corrections (<c>EntitlementProjectionStore</c>) and offline permit coverage cutoffs
/// (<c>OfflineLicencePermitIssuer</c>). The helpers <c>transfer_source_cutoff</c> and
/// <c>merchant_licence_proof_issuance</c> stay: the application still reads them.
/// </summary>
public partial class MoveLicenceProjectionTriggersToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER bound_entitlement_reconciliation_schedule ON public.entitlement_reconciliation_requests;
            DROP FUNCTION public.bound_entitlement_reconciliation_schedule();

            DROP TRIGGER shop_affiliation_consent_guard ON public.shop_affiliation_consent_events;
            DROP FUNCTION public.guard_shop_affiliation_consent();

            DROP TRIGGER guard_shop_activation ON public.shop_license_states;
            DROP FUNCTION public.guard_enforcement_activation();

            DROP TRIGGER guard_account_license_revision ON public.account_license_restrictions;
            DROP TRIGGER guard_shop_license_revision ON public.shop_license_states;
            DROP FUNCTION public.guard_license_projection();

            DROP TRIGGER guard_offline_permit_exception_cutoff ON public.offline_license_permits;
            DROP FUNCTION public.guard_offline_permit_exception_cutoff();

            DROP TRIGGER guard_transfer_permit ON public.offline_license_permits;
            DROP FUNCTION public.guard_transfer_permit();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
