using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the coverage, slot and affiliation triggers whose rules the writers own: affiliation delivery takes the
/// billing-account lock and then requires the recorded request, its refund boundary, a current term that no payment,
/// trial or grant created and a free slot (<c>ShopAffiliationStore</c>); slot requests and consents take the account
/// and then the shop's coverage lock before judging the paid term, cancellation revision, requester and free slot;
/// the exception, approval, replacement and transfer proposal writers name the state each update leaves and write
/// each event once. Also drops <c>guard_shop_affiliation_before_increases</c>, which no trigger executes.
/// </summary>
public partial class MoveCoverageAndAffiliationChecksToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER shop_affiliation_coverage_guard ON public.shop_affiliations;
            DROP FUNCTION public.guard_shop_affiliation_coverage();
            DROP FUNCTION public.guard_shop_affiliation_before_increases();
            DROP TRIGGER guard_slot_assignment ON public.coverage_slot_assignments;
            DROP FUNCTION public.guard_slot_assignment();

            DROP TRIGGER reserve_trial_coverage ON public.shop_affiliation_requests;
            DROP TRIGGER reserve_trial_coverage ON public.shop_affiliations;
            DROP FUNCTION public.reserve_trial_coverage();
            DROP TRIGGER reserve_paid_fulfilment_coverage ON public.shop_affiliation_requests;
            DROP TRIGGER reserve_paid_fulfilment_coverage ON public.shop_affiliations;
            DROP FUNCTION public.reserve_paid_fulfilment_coverage();
            DROP TRIGGER reserve_complimentary_coverage ON public.shop_affiliation_requests;
            DROP TRIGGER reserve_complimentary_coverage ON public.shop_affiliations;
            DROP FUNCTION public.reserve_complimentary_coverage();

            DROP TRIGGER guard_coverage_exception ON public.coverage_replacement_exceptions;
            DROP FUNCTION public.guard_coverage_exception();
            DROP TRIGGER guard_coverage_exception_approval ON public.coverage_replacement_exception_approvals;
            DROP FUNCTION public.guard_coverage_exception_approval();
            DROP TRIGGER guard_replacement ON public.coverage_replacements;
            DROP FUNCTION public.guard_coverage_replacement();
            DROP TRIGGER guard_coverage_transfer_proposal ON public.coverage_transfer_proposals;
            DROP FUNCTION public.guard_coverage_transfer_proposal();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
