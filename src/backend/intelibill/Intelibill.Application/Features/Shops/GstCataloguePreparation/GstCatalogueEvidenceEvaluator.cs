using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.GstCataloguePreparation;

public sealed record GstCatalogueTargetProfile(
    TaxRegime TaxRegime,
    string? Gstin,
    string StateCode,
    DateOnly EffectiveDate,
    int MinHsnDigits,
    int? ActiveConversionRevision);

public sealed record GstCatalogueEvaluationOutcome(
    GstCatalogueScanRowStatus Status,
    string? ProposedHsnCode,
    GstSupplyClass? ProposedSupplyClass,
    decimal? ProposedTaxRatePercent,
    string EvidenceSource,
    string? EvidenceSummary,
    string? EvidenceJson,
    string? ReviewReasonCode,
    string? GroupKey);

/// <summary>
/// Pure, deterministic classifier for PR 8 catalogue scan rows.
/// Never auto-applies unverified AI/lookup suggestions or ambiguous 0% rates.
/// </summary>
public static partial class GstCatalogueEvidenceEvaluator
{
    public const string ReasonMissingHsn = "MissingHsn";
    public const string ReasonShortHsn = "ShortHsn";
    public const string ReasonAmbiguousZeroRate = "AmbiguousZeroRate";
    public const string ReasonMultipleRateConditions = "MultipleRateConditions";
    public const string ReasonUnverifiedSuggestion = "UnverifiedSuggestion";
    public const string ReasonServiceSacRequired = "ServiceSacRequired";
    public const string ReasonConflictingLots = "ConflictingLots";
    public const string ReasonLookupFailed = "LookupFailed";

    public static string ComputeLotsVersionHash(IReadOnlyList<InventoryBatch> batches)
    {
        if (batches.Count == 0)
        {
            return "empty";
        }

        var builder = new StringBuilder();
        foreach (var batch in batches.OrderBy(b => b.Id))
        {
            builder.Append(batch.Id.ToString("N"));
            builder.Append(':').Append(batch.Version);
            builder.Append(':').Append(batch.SalesPrice.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            builder.Append(':').Append(batch.TaxRatePercent.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            builder.Append(':').Append(batch.TaxIncluded ? '1' : '0');
            builder.Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    public static string BuildVariantKey(string name, string? uom, string? barcode)
    {
        var key = $"{name.Trim().ToLowerInvariant()}|{(uom ?? string.Empty).Trim().ToLowerInvariant()}|{(barcode ?? string.Empty).Trim()}";
        return key.Length <= 256 ? key : key[..256];
    }

    public static GstCatalogueEvaluationOutcome EvaluateService(
        Service service,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt)
    {
        if (target.ActiveConversionRevision is { } rev && service.SalesGstApprovedRevision >= rev)
        {
            return AlreadyApplied(service.HsnCode, service.SupplyClass, service.TaxRatePercent, evaluatedAt);
        }

        if (target.TaxRegime == TaxRegime.Composition)
        {
            return new GstCatalogueEvaluationOutcome(
                GstCatalogueScanRowStatus.ReadyToApply,
                HsnCode.Normalize(service.HsnCode),
                service.SupplyClass,
                0m,
                "SavedCatalogue",
                "Composition seller issues bills of supply at 0% GST.",
                SerializeEvidence("SavedCatalogue", evaluatedAt, null, null, null),
                null,
                null);
        }

        var normalizedSac = HsnCode.Normalize(service.HsnCode);
        if (service.SupplyClass != GstSupplyClass.NonGst && normalizedSac is null)
        {
            return NeedsReview(null, service.SupplyClass, service.TaxRatePercent, "SavedCatalogue",
                "Service has no SAC code. Enter an applicable SAC code manually.",
                evaluatedAt, ReasonServiceSacRequired,
                BuildGroupKey(GstCatalogueSellableKind.Service, ReasonServiceSacRequired, null, "NA", service.TaxRatePercent));
        }

        if (service.SupplyClass != GstSupplyClass.NonGst
            && normalizedSac is not null && !HsnCode.HasAtLeastDigits(normalizedSac, target.MinHsnDigits))
        {
            return NeedsReview(normalizedSac, service.SupplyClass, service.TaxRatePercent, "SavedCatalogue",
                $"Saved SAC {normalizedSac} has fewer than {target.MinHsnDigits} digits.",
                evaluatedAt, ReasonShortHsn,
                BuildGroupKey(GstCatalogueSellableKind.Service, ReasonShortHsn, normalizedSac, "NA", service.TaxRatePercent));
        }

        if (service.TaxRatePercent == 0m && service.SupplyClass == GstSupplyClass.Taxable)
        {
            return NeedsReview(normalizedSac, null, 0m, "SavedCatalogue",
                "0% GST rate requires choosing Nil-rated, Exempt or Non-GST.",
                evaluatedAt, ReasonAmbiguousZeroRate,
                BuildGroupKey(GstCatalogueSellableKind.Service, ReasonAmbiguousZeroRate, normalizedSac, "NA", 0m));
        }

        if (service.TaxRatePercent > 0m && service.SupplyClass != GstSupplyClass.Taxable)
        {
            return NeedsReview(normalizedSac, GstSupplyClass.Taxable, service.TaxRatePercent, "SavedCatalogue",
                "Saved supply class conflicts with the positive tax rate.",
                evaluatedAt, ReasonMultipleRateConditions,
                BuildGroupKey(GstCatalogueSellableKind.Service, ReasonMultipleRateConditions, normalizedSac, "NA", service.TaxRatePercent));
        }

        return new GstCatalogueEvaluationOutcome(
            GstCatalogueScanRowStatus.ReadyToApply,
            normalizedSac,
            service.SupplyClass,
            service.TaxRatePercent,
            "SavedCatalogue",
            "Saved SAC, supply treatment and GST rate satisfy the target Regular profile.",
            SerializeEvidence("SavedCatalogue", evaluatedAt, null, null, null),
            null,
            null);
    }

    public static GstCatalogueEvaluationOutcome EvaluateItem(
        Item item,
        IReadOnlyList<InventoryBatch> nonVoidedBatches,
        IReadOnlyList<SupplierBillItemTaxEvidence> supplierEvidence,
        ExternalProductLookupResult? barcodeInfo,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions,
        bool lookupFailed,
        GstCatalogueTargetProfile target,
        DateTimeOffset evaluatedAt)
    {
        if (target.ActiveConversionRevision is { } rev && item.SalesGstApprovedRevision >= rev)
        {
            return AlreadyApplied(item.HsnCode, item.SupplyClass, item.DefaultTaxRatePercent, evaluatedAt);
        }

        if (target.TaxRegime == TaxRegime.Composition)
        {
            return new GstCatalogueEvaluationOutcome(
                GstCatalogueScanRowStatus.ReadyToApply,
                HsnCode.Normalize(item.HsnCode),
                item.SupplyClass,
                0m,
                "SavedCatalogue",
                "Composition seller issues bills of supply at 0% GST.",
                SerializeEvidence("SavedCatalogue", evaluatedAt, barcodeInfo, supplierEvidence, hsnSuggestions),
                null,
                null);
        }

        var distinctLotRates = nonVoidedBatches.Select(b => b.TaxRatePercent).Distinct().ToList();
        if (distinctLotRates.Count > 1)
        {
            return NeedsReview(
                HsnCode.Normalize(item.HsnCode),
                item.SupplyClass,
                null,
                "SavedCatalogue",
                "Active lots carry different tax rates. Review lots individually before approving.",
                evaluatedAt,
                ReasonConflictingLots,
                null,
                barcodeInfo,
                supplierEvidence,
                hsnSuggestions);
        }

        var observedRate = distinctLotRates.Count == 1 ? distinctLotRates[0] : item.DefaultTaxRatePercent;
        var savedHsn = HsnCode.Normalize(item.HsnCode);
        if (CanAutoReadyFromSaved(item.SupplyClass, savedHsn, observedRate, target.MinHsnDigits))
        {
            return new GstCatalogueEvaluationOutcome(
                GstCatalogueScanRowStatus.ReadyToApply,
                savedHsn,
                item.SupplyClass,
                observedRate,
                "SavedCatalogue",
                "Saved HSN, supply treatment and GST rate match the target Regular profile.",
                SerializeEvidence("SavedCatalogue", evaluatedAt, barcodeInfo, supplierEvidence, hsnSuggestions),
                null,
                null);
        }

        if (TryBuildSupplierReady(supplierEvidence, item, target, barcodeInfo, hsnSuggestions, evaluatedAt) is { } supplierReady)
        {
            return supplierReady;
        }

        return EvaluateFromSuggestionsOrFallback(
            item,
            savedHsn,
            observedRate,
            supplierEvidence,
            barcodeInfo,
            hsnSuggestions,
            lookupFailed,
            target,
            evaluatedAt);
    }

    private static bool CanAutoReadyFromSaved(
        GstSupplyClass supplyClass,
        string? savedHsn,
        decimal observedRate,
        int minHsnDigits)
    {
        if (supplyClass == GstSupplyClass.NonGst && observedRate == 0m)
        {
            return true;
        }

        if (savedHsn is null || !HsnCode.HasAtLeastDigits(savedHsn, minHsnDigits))
        {
            return false;
        }

        if (observedRate == 0m)
        {
            return supplyClass is GstSupplyClass.NilRated or GstSupplyClass.Exempt or GstSupplyClass.NonGst;
        }

        return supplyClass == GstSupplyClass.Taxable && observedRate > 0m;
    }

    private static GstCatalogueEvaluationOutcome AlreadyApplied(
        string? hsnCode,
        GstSupplyClass supplyClass,
        decimal rate,
        DateTimeOffset evaluatedAt) =>
        new(
            GstCatalogueScanRowStatus.Applied,
            HsnCode.Normalize(hsnCode),
            supplyClass,
            rate,
            "Approved",
            "Already approved for the current GST activation.",
            SerializeEvidence("Approved", evaluatedAt, null, null, null),
            null,
            null);

    private static GstCatalogueEvaluationOutcome NeedsReview(
        string? proposedHsn,
        GstSupplyClass? proposedSupplyClass,
        decimal? proposedRate,
        string source,
        string summary,
        DateTimeOffset evaluatedAt,
        string reasonCode,
        string? groupKey,
        ExternalProductLookupResult? barcodeInfo = null,
        IReadOnlyList<SupplierBillItemTaxEvidence>? supplierEvidence = null,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions = null) =>
        new(
            GstCatalogueScanRowStatus.NeedsReview,
            proposedHsn,
            proposedSupplyClass,
            proposedRate,
            source,
            summary,
            SerializeEvidence(source, evaluatedAt, barcodeInfo, supplierEvidence, hsnSuggestions),
            reasonCode,
            groupKey);

    private static string BuildGroupKey(
        GstCatalogueSellableKind kind,
        string reason,
        string? hsn,
        string? uom,
        decimal? rate)
    {
        var ratePart = rate.HasValue ? rate.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "varies";
        var key = $"{kind}|{reason}|{hsn ?? "none"}|{(uom ?? "none").Trim().ToUpperInvariant()}|{ratePart}";
        return key.Length <= 128 ? key : key[..128];
    }

    private static string SerializeEvidence(
        string source,
        DateTimeOffset evaluatedAt,
        ExternalProductLookupResult? barcodeInfo,
        IReadOnlyList<SupplierBillItemTaxEvidence>? supplierEvidence,
        IReadOnlyList<ExternalHsnSuggestion>? hsnSuggestions)
    {
        var payload = new
        {
            source,
            evaluatedAt,
            barcodeProductName = barcodeInfo?.ProductName,
            supplierMatches = supplierEvidence?.Take(5).Select(e => new { e.HsnCode, e.TaxRatePercent, e.InvoiceDate }).ToArray(),
            finderCandidates = hsnSuggestions?.Take(5).Select(s => new { s.HsnNumber, s.GstRate }).ToArray(),
        };
        return JsonSerializer.Serialize(payload);
    }
}
