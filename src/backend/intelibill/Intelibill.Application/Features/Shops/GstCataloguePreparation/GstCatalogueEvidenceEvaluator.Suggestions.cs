using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.GstCataloguePreparation;

public static partial class GstCatalogueEvidenceEvaluator
{
    private static GstCatalogueEvaluationOutcome? TryBuildSupplierReady(
        IReadOnlyList<SupplierBillItemTaxEvidence> supplierEvidence,
        Item item,
        GstCatalogueTargetProfile target,
        ExternalProductLookupResult? barcodeInfo,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions,
        DateTimeOffset evaluatedAt)
    {
        var validSupplierLines = supplierEvidence
            .Select(e => (Hsn: HsnCode.Normalize(e.HsnCode), Rate: e.TaxRatePercent))
            .Where(e => e.Hsn is not null && HsnCode.HasAtLeastDigits(e.Hsn, target.MinHsnDigits))
            .ToList();
        if (validSupplierLines.Count == 0)
        {
            return null;
        }

        var distinctPairs = validSupplierLines.Select(e => (e.Hsn!, e.Rate)).Distinct().ToList();
        if (distinctPairs.Count != 1)
        {
            var first = distinctPairs[0];
            return NeedsReview(
                new ProposedTax(first.Item1, null, first.Rate),
                new ReviewReason(
                    "SupplierBill",
                    "Supplier bills record multiple HSN or rate combinations for this product.",
                    evaluatedAt,
                    ReasonMultipleRateConditions,
                    BuildGroupKey(GstCatalogueSellableKind.Item, ReasonMultipleRateConditions, first.Item1, item.Uom, null)),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        var (supplierHsn, supplierRate) = distinctPairs[0];
        if (supplierRate == 0m)
        {
            return NeedsReview(
                new ProposedTax(supplierHsn, null, 0m),
                new ReviewReason(
                    "SupplierBill",
                    "Supplier bill shows 0% GST. Confirm whether the product is Nil-rated, Exempt or Non-GST.",
                    evaluatedAt,
                    ReasonAmbiguousZeroRate,
                    BuildGroupKey(GstCatalogueSellableKind.Item, ReasonAmbiguousZeroRate, supplierHsn, item.Uom, 0m)),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        return new GstCatalogueEvaluationOutcome(
            GstCatalogueScanRowStatus.ReadyToApply,
            supplierHsn,
            GstSupplyClass.Taxable,
            supplierRate,
            "SupplierBill",
            $"Matched consistent supplier bill evidence: HSN {supplierHsn} at {supplierRate:0.##}%.",
            SerializeEvidence("SupplierBill", evaluatedAt, barcodeInfo, supplierEvidence, hsnSuggestions),
            null,
            null);
    }

    private readonly record struct SuggestionLookup(
        IReadOnlyList<SupplierBillItemTaxEvidence> SupplierEvidence,
        ExternalProductLookupResult? BarcodeInfo,
        IReadOnlyList<ExternalHsnSuggestion>? HsnSuggestions,
        bool LookupFailed);

    private static GstCatalogueEvaluationOutcome EvaluateFromSuggestionsOrFallback(
        Item item,
        string? savedHsn,
        decimal observedRate,
        SuggestionLookup suggestionLookup,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt)
    {
        var (supplierEvidence, barcodeInfo, hsnSuggestions, lookupFailed) = suggestionLookup;

        var source = barcodeInfo is not null ? "BarcodeAndHsnFinder" : "HsnFinder";
        var validCandidates = ExtractValidCandidates(hsnSuggestions);

        if (validCandidates.Count == 0)
        {
            return BuildNoCandidateOutcome(
                new SavedItemTax(item, savedHsn, observedRate),
                source,
                lookupFailed,
                target,
                evaluatedAt,
                new CatalogueEvidence(barcodeInfo, supplierEvidence, hsnSuggestions));
        }

        if (validCandidates.Count > 1)
        {
            var top = validCandidates[0];
            return NeedsReview(
                new ProposedTax(top.Hsn, top.Rate > 0m ? GstSupplyClass.Taxable : null, top.Rate),
                new ReviewReason(
                    source,
                    "Multiple HSN or rate conditions matched (pack, label or price conditions may differ). Confirm manually.",
                    evaluatedAt,
                    ReasonMultipleRateConditions,
                    BuildGroupKey(GstCatalogueSellableKind.Item, ReasonMultipleRateConditions, top.Hsn, item.Uom, null)),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        return BuildSingleCandidateOutcome(
            item,
            validCandidates[0],
            source,
            target,
            evaluatedAt,
            new CatalogueEvidence(barcodeInfo, supplierEvidence, hsnSuggestions));
    }

    private static List<(string Hsn, decimal Rate)> ExtractValidCandidates(IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions)
    {
        var validCandidates = new List<(string Hsn, decimal Rate)>();
        foreach (var suggestion in hsnSuggestions ?? [])
        {
            var normalizedHsn = HsnCode.Normalize(suggestion.HsnNumber);
            if (normalizedHsn is not null && TryParseGstRate(suggestion.GstRate, out var parsedRate))
            {
                var candidate = (normalizedHsn, parsedRate);
                if (!validCandidates.Contains(candidate))
                {
                    validCandidates.Add(candidate);
                }
            }
        }

        return validCandidates;
    }

    private readonly record struct SavedItemTax(
        Item Item,
        string? SavedHsn,
        decimal ObservedRate);

    private readonly record struct CatalogueEvidence(
        ExternalProductLookupResult? BarcodeInfo,
        IReadOnlyList<SupplierBillItemTaxEvidence> SupplierEvidence,
        IReadOnlyList<ExternalHsnSuggestion>? HsnSuggestions);

    private static GstCatalogueEvaluationOutcome BuildNoCandidateOutcome(
        SavedItemTax savedItemTax,
        string source,
        bool lookupFailed,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt,
        CatalogueEvidence catalogueEvidence)
    {
        var (item, savedHsn, observedRate) = savedItemTax;
        var (barcodeInfo, supplierEvidence, hsnSuggestions) = catalogueEvidence;

        if (lookupFailed)
        {
            return new GstCatalogueEvaluationOutcome(
                GstCatalogueScanRowStatus.FailedLookup,
                savedHsn,
                item.SupplyClass,
                observedRate,
                source,
                "External lookup could not be reached. Retry lookups or review manually.",
                SerializeEvidence(source, evaluatedAt, barcodeInfo, supplierEvidence, hsnSuggestions),
                ReasonLookupFailed,
                null);
        }

        var reason = savedHsn is null
            ? ReasonMissingHsn
            : !HsnCode.HasAtLeastDigits(savedHsn, target.MinHsnDigits)
                ? ReasonShortHsn
                : ReasonAmbiguousZeroRate;
        var summary = reason switch
        {
            ReasonShortHsn => $"Saved HSN {savedHsn} is shorter than the required {target.MinHsnDigits} digits.",
            ReasonAmbiguousZeroRate => "0% GST rate requires choosing Nil-rated, Exempt or Non-GST.",
            _ => "No HSN match found. Review and enter the applicable HSN and GST rate.",
        };
        return NeedsReview(
            new ProposedTax(savedHsn, observedRate == 0m ? null : item.SupplyClass, observedRate),
            new ReviewReason(
                barcodeInfo is not null ? "BarcodeOnly" : "SavedCatalogue",
                summary,
                evaluatedAt,
                reason,
                BuildGroupKey(GstCatalogueSellableKind.Item, reason, savedHsn, item.Uom, observedRate)),
            barcodeInfo,
            supplierEvidence,
            hsnSuggestions);
    }

    private static GstCatalogueEvaluationOutcome BuildSingleCandidateOutcome(
        Item item,
        (string Hsn, decimal Rate) only,
        string source,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt,
        CatalogueEvidence catalogueEvidence)
    {
        var (barcodeInfo, supplierEvidence, hsnSuggestions) = catalogueEvidence;

        if (!HsnCode.HasAtLeastDigits(only.Hsn, target.MinHsnDigits))
        {
            return NeedsReview(
                new ProposedTax(only.Hsn, only.Rate > 0m ? GstSupplyClass.Taxable : null, only.Rate),
                new ReviewReason(
                    source,
                    $"Suggested HSN {only.Hsn} has fewer than {target.MinHsnDigits} digits.",
                    evaluatedAt,
                    ReasonShortHsn,
                    BuildGroupKey(GstCatalogueSellableKind.Item, ReasonShortHsn, only.Hsn, item.Uom, only.Rate)),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        if (only.Rate == 0m)
        {
            return NeedsReview(
                new ProposedTax(only.Hsn, null, 0m),
                new ReviewReason(
                    source,
                    "Suggested 0% GST requires owner confirmation of Nil-rated, Exempt or Non-GST treatment.",
                    evaluatedAt,
                    ReasonAmbiguousZeroRate,
                    BuildGroupKey(GstCatalogueSellableKind.Item, ReasonAmbiguousZeroRate, only.Hsn, item.Uom, 0m)),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        // An external HSN finder suggestion alone still requires owner confirmation (single or group).
        return NeedsReview(
            new ProposedTax(only.Hsn, GstSupplyClass.Taxable, only.Rate),
            new ReviewReason(
                source,
                $"Suggested HSN {only.Hsn} at {only.Rate:0.##}% from product lookup. Confirm before applying.",
                evaluatedAt,
                ReasonUnverifiedSuggestion,
                BuildGroupKey(GstCatalogueSellableKind.Item, ReasonUnverifiedSuggestion, only.Hsn, item.Uom, only.Rate)),
            barcodeInfo,
            supplierEvidence,
            hsnSuggestions);
    }

    private static bool TryParseGstRate(string? raw, out decimal rate)
    {
        rate = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim().TrimEnd('%').Trim();
        return decimal.TryParse(
                trimmed,
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out rate)
            && rate is >= 0m and <= 100m;
    }
}
