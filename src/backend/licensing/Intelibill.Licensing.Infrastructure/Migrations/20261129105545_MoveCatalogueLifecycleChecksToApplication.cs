using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the catalogue lifecycle checks. <c>PlanVersion</c> and <c>TrialPolicyVersion</c> own the Draft to Published to
/// Retired state machine, one revision per change, the successor's source, and build the publication and retirement
/// evidence from the version itself; the publish and retire handlers write the public offer and its withdrawal and
/// retire a predecessor only for the successor they publish, all under the catalogue fences. The evidence trigger
/// <c>refuse_catalogue_evidence_loss</c> stays.
/// </summary>
public partial class MoveCatalogueLifecycleChecksToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER plan_versions_draft_guard ON public.plan_versions;
            DROP TRIGGER trial_policy_versions_draft_guard ON public.trial_policy_versions;
            DROP TRIGGER plan_successor_source ON public.plan_versions;
            DROP TRIGGER trial_successor_source ON public.trial_policy_versions;
            DROP TRIGGER public_catalogue_offer_required ON public.plan_versions;
            DROP TRIGGER catalogue_publication_state_required ON public.catalogue_publications;
            DROP TRIGGER catalogue_retirement_state_required ON public.catalogue_retirements;
            DROP TRIGGER plan_retirement_evidence_required ON public.plan_versions;
            DROP FUNCTION public.guard_catalogue_draft_version();
            DROP FUNCTION public.guard_catalogue_version_insert();
            DROP FUNCTION public.require_catalogue_offer();
            DROP FUNCTION public.require_catalogue_publication_state();
            DROP FUNCTION public.require_catalogue_retirement_state();
            DROP FUNCTION public.require_plan_retirement_evidence();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
