using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Infrastructure.Services.Exports;

internal static partial class Gstr3bExportPresentation
{
    private static Gstr3bExportTable Adjustments(Gstr3bFiguresDto figures) => new(
        "Adjustments",
        [
            new("Adjustment ID", 37),
            new("Row", 9),
            new("Basis", 23),
            .. MoneyColumns(TaxColumns.Skip(1), "Effective amount"),
            new("Reason and evidence", 53),
            new("Recorded by user ID", 37),
            new("Recorded at (UTC)", 24),
            new("Reverses adjustment ID", 37),
        ],
        figures.Adjustments.Select(AdjustmentRow));

    private static Gstr3bExportRow AdjustmentRow(Gstr3bAdjustmentDto row)
    {
        var effectiveAmount = row.ReversesAdjustmentId.HasValue ? default(Gstr3bAmounts) - row.Amounts : row.Amounts;
        return new(
        [
            row.Id.ToString(),
            RowLabel(row.Row).Number,
            AdjustmentBasis(row.Basis),
            .. Amounts(effectiveAmount).Skip(1),
            row.OffsetReference is null ? row.Reason : $"{row.Reason}\nOffset {row.OffsetReference} / Document {row.RcmDocumentId:D}",
            row.CreatedBy.ToString(),
            Timestamp(row.CreatedAt),
            row.ReversesAdjustmentId?.ToString(),
        ]);
    }

    private static string AdjustmentBasis(string code) => code switch
    {
        nameof(Gstr3bAdjustmentBasis.Rule42) => "Rule 42",
        nameof(Gstr3bAdjustmentBasis.Rule43) => "Rule 43",
        nameof(Gstr3bAdjustmentBasis.Section175) => "Section 17(5)",
        nameof(Gstr3bAdjustmentBasis.Rule37NonPayment) => "Rule 37 non-payment",
        nameof(Gstr3bAdjustmentBasis.Section164) => "Section 16(4)",
        nameof(Gstr3bAdjustmentBasis.PlaceOfSupply) => "Place of supply",
        nameof(Gstr3bAdjustmentBasis.Reclaim) => "Reclaim",
        nameof(Gstr3bAdjustmentBasis.Other) => "Other",
        nameof(Gstr3bAdjustmentBasis.RcmOffset) => "Recipient GST offset proof",
        _ => code,
    };

    private static Gstr3bExportTable Checklist(Gstr3bFiguresDto figures) => new(
        "Checklist",
        [new("Check", 26), new("Details", 65), new("Count", 12)],
        figures.Checklist.Select(item => new Gstr3bExportRow([item.Code, ChecklistLabel(item.Code), Gstr3bExportCell.Count(item.Count)])));

    private static string ChecklistLabel(string code) => code switch
    {
        "Gstr2bNotImported" => "The applicable GSTR-2B statement has not been imported",
        "Gstr2bOpenCases" => "GSTR-2B cases still need review",
        "Gstr1NotFiled" => "GSTR-1/IFF filed source is unavailable",
        "DocumentsMissing" => "Source documents are missing",
        "HsnMissing" => "Outward lines are missing an HSN or SAC",
        "AdjustmentsPresent" => "Manual adjustments are included",
        "DeferredReclaimAvailable" => "Earlier temporary reversals may be eligible for reclaim",
        "NeedsClassReview" => "Supply classifications still need review",
        "RcmReferenceMissing" => "Required RCM self-invoice references are missing",
        "RcmOffsetUnverified" => "RCM liability is visible while recipient GST offset evidence remains unverified",
        "RcmOffsetExceedsEligible" => "Recorded RCM offset exceeds eligible book taxes",
        "PortalAmendmentSummaryMissing" => "Portal amendment differences are unavailable for some statement lines",
        "BooksItcAbovePortal" => "Book credit above supporting statement tax is held for review",
        "PendingOnlyInBooks" => "Pending book documents have no matching statement line",
        "PortalPosClassificationUnavailable" => "Portal comparisons for composition and UIN recipients are unavailable",
        "ReversalEvidenceUnavailable" => "Earlier reversal or eligibility evidence remains unverified",
        "PeriodNotEnded" => "The filing period is still open",
        _ => code,
    };

    private static Gstr3bExportTable Reconciliation(Gstr3bFiguresDto figures) => new(
        "Reconciliation",
        [new("Source or reason for variation", 58), .. MoneyColumns(TaxColumns, "Amount")],
        [
            new(["Only in books (pending review)", .. Amounts(figures.OnlyInBooks)]),
            new(["Open reconciliation cases", .. Amounts(figures.OpenCases)]),
            new(["Books ITC held above statement tax", .. Amounts(figures.HeldItc)]),
            new(["Unregistered-supplier RCM (not in GSTR-2B)", .. Amounts(figures.UnregisteredRcm)]),
        ]);

    private static Gstr3bExportTable Reclaims(Gstr3bFiguresDto figures) => new(
        "Reclaim suggestions",
        [
            new("Case ID", 37), new("Bill ID", 37), new("Supplier GSTIN", 18), new("Document number", 32),
            .. MoneyColumns(TaxColumns.Skip(1), "Potential ITC"),
        ],
        figures.ReclaimSuggestions.Select(row => new Gstr3bExportRow(
            [row.CaseId.ToString(), row.BillId?.ToString(), row.SupplierGstin, row.DocumentNumber, .. Amounts(row.Amounts).Skip(1)])));

    private static Gstr3bExportTable About(Gstr3bExportData data)
    {
        var worksheet = data.Worksheet;
        var figures = data.Figures;
        var threshold = FormattableString.Invariant($"Absolute differences above INR {figures.DifferenceThreshold:0.00} are highlighted.");
        return new("About", [new("Field", 33), new("Value", 83)],
        [
            new(["GSTIN", worksheet.Gstin]),
            new(["Period", worksheet.Period]),
            new(["Period start", Date(worksheet.PeriodStart)]),
            new(["Period end", Date(worksheet.PeriodEnd)]),
            new(["Return status", worksheet.Status]),
            new(["Exported view", data.View == "filed" ? "Filed snapshot" : "Current worksheet"]),
            new(["Generated at (UTC)", Timestamp(data.GeneratedAt)]),
            new(["Selected figures hash", figures.FiguresHash]),
            new(["Current figures hash", worksheet.Current.FiguresHash]),
            new(["Prepared figures hash", worksheet.PreparedHash]),
            new(["Filed figures hash", worksheet.FiledHash]),
            new(["Current figures differ from filed", YesNo(worksheet.ChangedSinceFiling)]),
            new(["GSTR-1 / IFF source", Gstr1Source(figures.Gstr1Source)]),
            new(["GSTR-2B source", figures.Statements.Count == 0 ? "Unavailable" : "See GSTR-2B statements"]),
            new(["Comparison scope", "Based on available sources. GSTR-1A and other portal-only data are outside this comparison."]),
            new(["Net ITC", "Where available, the 4C comparison is calculated from the available comparison figures."]),
            new(["Difference", $"Books minus auto-populated, in INR. {threshold}"]),
            new(["Table 5", "The main summary shows interstate figures. The Table 5 section shows both jurisdictions."]),
            new(["RCM documentation", RcmWorksheetNote]),
            new(["Purpose", Disclaimer]),
        ]);
    }

    private static string Gstr1Source(string source) => source switch
    {
        "Filed" => "Filed snapshot",
        "Live" => "Live draft data",
        "Missing" => "Unavailable",
        _ => source,
    };
}
