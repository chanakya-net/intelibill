namespace Intelibill.Application.Features.GstReturns.Gstr3b;

internal static class Gstr3bReadiness
{
    internal static Gstr3bChecklistItemDto[] Build(Gstr3bSources source, Gstr3bRcmCredit rcm)
    {
        Gstr3bChecklistItemDto[] checks =
        [
            new("Gstr2bNotImported", source.InwardComparison.Statement is null ? 1 : 0),
            new("Gstr2bOpenCases", source.Cases.OpenCount),
            new("Gstr1NotFiled", source.OutwardComparison.Source == "Filed" ? 0 : 1),
            new("DocumentsMissing", source.MissingDocuments),
            new("HsnMissing", source.MissingHsn),
            new("NeedsClassReview", source.NeedsClassReview),
            new("AdjustmentsPresent", source.Adjustments.Count),
            new("DeferredReclaimAvailable", source.Cases.ReclaimSuggestionCount ?? source.Cases.ReclaimSuggestions.Count),
            new("RcmReferenceMissing", source.Cases.RcmReferences.Count),
            new("RcmOffsetUnverified", rcm.HasUnverified ? 1 : 0),
            new("RcmOffsetExceedsEligible", rcm.OffsetsAboveCurrentEvidence ? 1 : 0),
            new("BooksItcAbovePortal", source.InwardComparison.HeldItc == default ? 0 : 1),
            new("PortalAmendmentSummaryMissing", source.InwardComparison.Portal?.AmendmentsNeedingPortalSummary.Count ?? 0),
            new("PendingOnlyInBooks", source.Cases.OnlyInBooksCount),
            new("PortalPosClassificationUnavailable", source.OutwardComparison.RegisteredPosUnavailable ? 1 : 0),
        ];

        return checks.Where(check => check.Count > 0).ToArray();
    }
}
