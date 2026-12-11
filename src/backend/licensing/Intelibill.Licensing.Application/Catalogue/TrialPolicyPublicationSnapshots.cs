using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The approved snapshot of a trial policy draft, taken for its preview and again under lock to publish it.</summary>
internal static class TrialPolicyPublicationSnapshots
{
    internal static ErrorOr<string> Snapshot(ICataloguePublicationApproval approval, TrialPolicyVersion? draft,
        CataloguePreparation prepared)
    {
        if (draft is null || draft.Id != prepared.VersionId || draft.Revision != prepared.ExpectedVersion)
        {
            return Errors.Catalogue.PublicationConflict;
        }

        if (!approval.Allows(draft.Source))
        {
            return Errors.Catalogue.PublicationNotApproved;
        }

        if (CatalogueAuthority.ToError(CatalogueDraftRules.Check(draft.Facts)) is { } invalid)
        {
            return invalid;
        }

        if (CatalogueDraftRules.Missing(draft.Facts).Length != 0)
        {
            return Errors.Catalogue.Incomplete;
        }

        var facts = ToSnapshot(draft);
        var json = JsonSerializer.Serialize(facts, CataloguePublicationOperation.Json);
        return approval.Approves(CataloguePublicationOperation.Hash(json), draft.Id, facts.TrialTermsVersion)
            ? json : Errors.Catalogue.PublicationNotApproved;
    }

    internal static PublishedTrialPolicyV1 ToSnapshot(TrialPolicyVersion draft) =>
        new(draft.Id, draft.VersionNumber, draft.DurationDays, draft.ActiveMemberCap!.Value,
            draft.MaxConcurrentTrialShops!.Value, draft.TrialTermsVersion!, draft.Source == CatalogueSource.DevelopmentFixture);
}
