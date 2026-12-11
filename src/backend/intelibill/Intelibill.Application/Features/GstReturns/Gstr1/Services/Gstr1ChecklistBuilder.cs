using System.Globalization;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Produces the 12-item GSTR-1 pre-filing checklist (Blocking, Warning, Info) with bounded sample references.
/// </summary>
public static class Gstr1ChecklistBuilder
{
    private const int MaxSamples = 5;

#pragma warning disable CA1062 // An explicit null guard on docsResult and input would change exception behavior.
    public static IReadOnlyList<Gstr1ChecklistItem> Build(
        Gstr1SourceInput input,
        IReadOnlyList<ClassifiedGstr1Document> documents,
        Gstr1DocumentsBuildResult docsResult)
    {
        var items = new List<Gstr1ChecklistItem>();
        var activeDocs = documents.Where(d => !d.IsCancelled).ToArray();

        AddBlockingItems(items, input, activeDocs);
        AddWarningItems(items, input, activeDocs, docsResult);
        AddInfoItems(items, input, activeDocs);

        return items;
    }
#pragma warning restore CA1062

    private static void AddBlockingItems(
        List<Gstr1ChecklistItem> items,
        Gstr1SourceInput input,
        IReadOnlyList<ClassifiedGstr1Document> activeDocs)
    {
        var facts = input.ChecklistFacts;
        if (facts.SnapshotlessSaleCount > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.SnapshotlessSales,
                Gstr1ChecklistSeverity.Blocking,
                facts.SnapshotlessSaleCount,
                facts.SnapshotlessSaleSamples.Take(MaxSamples).ToArray()));
        }

        if (facts.UnprojectedSalesCount > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.UnprojectedSales,
                Gstr1ChecklistSeverity.Blocking,
                facts.UnprojectedSalesCount,
                facts.UnprojectedSaleSamples.Take(MaxSamples).ToArray()));
        }

        AddDocumentBlockingItems(items, input, activeDocs);

        if (input.Today <= input.Key.PeriodEnd)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.PeriodNotEnded,
                Gstr1ChecklistSeverity.Blocking,
                1,
                [input.Key.PeriodEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)]));
        }

        var distinctSellerGstins = activeDocs
            .Select(doc => doc.SellerGstin)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(g => g, StringComparer.Ordinal)
            .ToArray();
        if (distinctSellerGstins.Length > 1
            || (distinctSellerGstins.Length == 1
                && !string.Equals(distinctSellerGstins[0], input.Key.Gstin, StringComparison.Ordinal)))
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.GstinChangedInPeriod,
                Gstr1ChecklistSeverity.Blocking,
                distinctSellerGstins.Length,
                distinctSellerGstins.Take(MaxSamples).ToArray()));
        }
    }

    private static void AddDocumentBlockingItems(
        List<Gstr1ChecklistItem> items,
        Gstr1SourceInput input,
        IReadOnlyList<ClassifiedGstr1Document> activeDocs)
    {
        // Match checkout (InvoiceRegularParticulars) and catalogue rules: NonGst supplies do not require an HSN/SAC.
        var missingHsnDocs = activeDocs
            .Where(doc => doc.Lines.Any(line =>
                line.SupplyClass != GstSupplyClass.NonGst
                && !HsnCode.HasAtLeastDigits(line.HsnSac, input.MinimumHsnDigits)))
            .Select(doc => doc.DocNumber)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (missingHsnDocs.Length > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.MissingHsn,
                Gstr1ChecklistSeverity.Blocking,
                missingHsnDocs.Length,
                missingHsnDocs.Take(MaxSamples).ToArray()));
        }

        var invalidBuyerDocs = activeDocs
            .Where(doc => doc.IsRegisteredBuyer
                && (!Gstin.IsValid(doc.BuyerGstin)
                    || string.Equals(doc.BuyerGstin, doc.SellerGstin, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(doc.BuyerGstin, input.Key.Gstin, StringComparison.OrdinalIgnoreCase)))
            .Select(doc => doc.DocNumber)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (invalidBuyerDocs.Length > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.InvalidBuyerGstin,
                Gstr1ChecklistSeverity.Blocking,
                invalidBuyerDocs.Length,
                invalidBuyerDocs.Take(MaxSamples).ToArray()));
        }
    }

    private static void AddWarningItems(
        List<Gstr1ChecklistItem> items,
        Gstr1SourceInput input,
        IReadOnlyList<ClassifiedGstr1Document> activeDocs,
        Gstr1DocumentsBuildResult docsResult)
    {
        var classReviewDocs = activeDocs
            .Where(doc => doc.Lines.Any(line => line.NeedsClassReview))
            .Select(doc => doc.DocNumber)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (classReviewDocs.Length > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.NeedsClassReview,
                Gstr1ChecklistSeverity.Warning,
                classReviewDocs.Length,
                classReviewDocs.Take(MaxSamples).ToArray()));
        }

        var lateCreditNotes = activeDocs
            .Where(IsPastCreditNoteTimeLimit)
            .Select(doc => doc.DocNumber)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (lateCreditNotes.Length > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.CreditNoteTimeLimit,
                Gstr1ChecklistSeverity.Warning,
                lateCreditNotes.Length,
                lateCreditNotes.Take(MaxSamples).ToArray()));
        }

        if (docsResult.GapCount > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.NumberingGaps,
                Gstr1ChecklistSeverity.Warning,
                docsResult.GapCount,
                docsResult.GapSamples.Take(MaxSamples).ToArray()));
        }

        if (input.ChecklistFacts.PreviousPeriodNotFiled)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.PreviousPeriodNotFiled,
                Gstr1ChecklistSeverity.Warning,
                1,
                []));
        }
    }

    private static void AddInfoItems(
        List<Gstr1ChecklistItem> items,
        Gstr1SourceInput input,
        IReadOnlyList<ClassifiedGstr1Document> activeDocs)
    {
        var carriedForwardDocs = activeDocs
            .Where(doc => doc.CarriedForwardFrom.HasValue)
            .Select(doc => doc.DocNumber)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        if (carriedForwardDocs.Length > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.CarriedForward,
                Gstr1ChecklistSeverity.Info,
                carriedForwardDocs.Length,
                carriedForwardDocs.Take(MaxSamples).ToArray()));
        }

        var facts = input.ChecklistFacts;
        if (facts.RefusedSupplyCount > 0)
        {
            items.Add(new Gstr1ChecklistItem(
                Gstr1ChecklistCodes.RefusedSupplyTypes,
                Gstr1ChecklistSeverity.Info,
                facts.RefusedSupplyCount,
                facts.RefusedSupplySamples.Take(MaxSamples).ToArray()));
        }
    }

    /// <summary>
    /// Section 34(2) CGST Act: credit notes must be declared no later than 30 November following the end
    /// of the financial year in which the original supply was made.
    /// </summary>
    private static bool IsPastCreditNoteTimeLimit(ClassifiedGstr1Document doc)
    {
        if (doc.DocKind != GstDocumentKind.CreditNote || doc.OriginalDocDate is not { } origDate)
        {
            return false;
        }

        var origFy = FiscalYear.ForBusinessDate(origDate);
        var deadline = new DateOnly(origFy.StartYear + 1, 11, 30);
        return doc.DocDate > deadline;
    }
}
