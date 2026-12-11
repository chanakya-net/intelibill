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
                first.Item1,
                null,
                first.Rate,
                "SupplierBill",
                "Supplier bills record multiple HSN or rate combinations for this product.",
                evaluatedAt,
                ReasonMultipleRateConditions,
                BuildGroupKey(GstCatalogueSellableKind.Item, ReasonMultipleRateConditions, first.Item1, item.Uom, null),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        var (supplierHsn, supplierRate) = distinctPairs[0];
        if (supplierRate == 0m)
        {
            return NeedsReview(
                supplierHsn,
                null,
                0m,
                "SupplierBill",
                "Supplier bill shows 0% GST. Confirm whether the product is Nil-rated, Exempt or Non-GST.",
                evaluatedAt,
                ReasonAmbiguousZeroRate,
                BuildGroupKey(GstCatalogueSellableKind.Item, ReasonAmbiguousZeroRate, supplierHsn, item.Uom, 0m),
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

    private static GstCatalogueEvaluationOutcome EvaluateFromSuggestionsOrFallback(
        Item item,
        string? savedHsn,
        decimal observedRate,
        IReadOnlyList<SupplierBillItemTaxEvidence> supplierEvidence,
        ExternalProductLookupResult? barcodeInfo,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions,
        bool lookupFailed,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt)
    {
        var source = barcodeInfo is not null ? "BarcodeAndHsnFinder" : "HsnFinder";
        var validCandidates = ExtractValidCandidates(hsnSuggestions);

        if (validCandidates.Count == 0)
        {
            return BuildNoCandidateOutcome(
                item, savedHsn, observedRate, source, lookupFailed, target, evaluatedAt, barcodeInfo, supplierEvidence, hsnSuggestions);
        }

        if (validCandidates.Count > 1)
        {
            var top = validCandidates[0];
            return NeedsReview(
                top.Hsn,
                top.Rate > 0m ? GstSupplyClass.Taxable : null,
                top.Rate,
                source,
                "Multiple HSN or rate conditions matched (pack, label or price conditions may differ). Confirm manually.",
                evaluatedAt,
                ReasonMultipleRateConditions,
                BuildGroupKey(GstCatalogueSellableKind.Item, ReasonMultipleRateConditions, top.Hsn, item.Uom, null),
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
            barcodeInfo,
            supplierEvidence,
            hsnSuggestions);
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

    private static GstCatalogueEvaluationOutcome BuildNoCandidateOutcome(
        Item item,
        string? savedHsn,
        decimal observedRate,
        string source,
        bool lookupFailed,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt,
        ExternalProductLookupResult? barcodeInfo,
        IReadOnlyList<SupplierBillItemTaxEvidence> supplierEvidence,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions)
    {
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
            savedHsn,
            observedRate == 0m ? null : item.SupplyClass,
            observedRate,
            barcodeInfo is not null ? "BarcodeOnly" : "SavedCatalogue",
            summary,
            evaluatedAt,
            reason,
            BuildGroupKey(GstCatalogueSellableKind.Item, reason, savedHsn, item.Uom, observedRate),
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
        ExternalProductLookupResult? barcodeInfo,
        IReadOnlyList<SupplierBillItemTaxEvidence> supplierEvidence,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions)
    {
        if (!HsnCode.HasAtLeastDigits(only.Hsn, target.MinHsnDigits))
        {
            return NeedsReview(
                only.Hsn,
                only.Rate > 0m ? GstSupplyClass.Taxable : null,
                only.Rate,
                source,
                $"Suggested HSN {only.Hsn} has fewer than {target.MinHsnDigits} digits.",
                evaluatedAt,
                ReasonShortHsn,
                BuildGroupKey(GstCatalogueSellableKind.Item, ReasonShortHsn, only.Hsn, item.Uom, only.Rate),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        if (only.Rate == 0m)
        {
            return NeedsReview(
                only.Hsn,
                null,
                0m,
                source,
                "Suggested 0% GST requires owner confirmation of Nil-rated, Exempt or Non-GST treatment.",
                evaluatedAt,
                ReasonAmbiguousZeroRate,
                BuildGroupKey(GstCatalogueSellableKind.Item, ReasonAmbiguousZeroRate, only.Hsn, item.Uom, 0m),
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        // An external HSN finder suggestion alone still requires owner confirmation (single or group).
        return NeedsReview(
            only.Hsn,
            GstSupplyClass.Taxable,
            only.Rate,
            source,
            $"Suggested HSN {only.Hsn} at {only.Rate:0.##}% from product lookup. Confirm before applying.",
            evaluatedAt,
            ReasonUnverifiedSuggestion,
            BuildGroupKey(GstCatalogueSellableKind.Item, ReasonUnverifiedSuggestion, only.Hsn, item.Uom, only.Rate),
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
