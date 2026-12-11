using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>
/// The approved snapshot of a plan draft and the published trial policy it binds, taken for its preview and again under
/// lock to publish it.
/// </summary>
internal static class PlanPublicationSnapshots
{
    internal static ErrorOr<(PublishedPlanTermsV1 Terms, string Json)> Snapshot(ICataloguePublicationApproval approval,
        CataloguePreparation prepared, Plan? plan, PlanVersion? draft, TrialPolicyVersion? trial)
    {
        if (plan is null || draft is null || draft.Id != prepared.VersionId || draft.Revision != prepared.ExpectedVersion)
        {
            return Errors.Catalogue.PublicationConflict;
        }

        if (!approval.Allows(draft.Source) || approval.AccountingTreatmentReference is not { } accounting)
        {
            return Errors.Catalogue.PublicationNotApproved;
        }

        if (CatalogueAuthority.ToError(CatalogueDraftRules.Check(plan.Kind, draft.Facts)) is { } invalid)
        {
            return invalid;
        }

        if (CatalogueDraftRules.Missing(plan.Kind, draft.Facts).Length != 0)
        {
            return Errors.Catalogue.Incomplete;
        }

        if (trial is null || trial.Id != prepared.TrialPolicyVersionId || trial.Source != draft.Source)
        {
            return Errors.Catalogue.PublishedTrialRequired;
        }

        var terms = ToTerms(plan, draft, trial);
        var json = JsonSerializer.Serialize(new PlanPublicationSnapshot(terms, draft.NegotiationReason, accounting,
            draft.SourceVersionId, draft.SourceExpectedVersion),
            CataloguePublicationOperation.Json);
        if (!approval.Approves(CataloguePublicationOperation.Hash(json), draft.Id, terms.TrialPolicy.TrialTermsVersion,
                terms.CustomerTermsVersion, terms.RefundPolicyVersion))
        {
            return Errors.Catalogue.PublicationNotApproved;
        }

        return (terms, json);
    }

    private static PublishedPlanTermsV1 ToTerms(Plan plan, PlanVersion draft, TrialPolicyVersion trial) =>
        new(plan.Id, draft.Id, draft.VersionNumber, CatalogueDraftViews.KindName(plan.Kind), draft.Name,
            draft.MonthlyPricePaise, draft.AnnualPricePaise, draft.IncludedShops!.Value, draft.MembersPerShop!.Value,
            draft.ExtraShopsOffered!.Value, draft.ExtraShopMonthlyPricePaise, draft.ExtraShopAnnualPricePaise,
            draft.CustomerTermsVersion!, draft.RefundPolicyVersion!, TrialPolicyPublicationSnapshots.ToSnapshot(trial),
            draft.Source == CatalogueSource.DevelopmentFixture);

    private sealed record PlanPublicationSnapshot(PublishedPlanTermsV1 Plan, string? NegotiationReason,
        string AccountingTreatmentReference, Guid? SourceVersionId, int? SourceExpectedVersion);
}
