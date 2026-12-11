using System.Globalization;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Pure assembler that transforms outward ledger rows and supporting facts into a deterministic
/// <see cref="Gstr1Report"/> for either <see cref="GstReturnType.Gstr1"/> or <see cref="GstReturnType.Iff"/>.
/// </summary>
public static class Gstr1ReportAssembler
{
    public static Gstr1Report Assemble(Gstr1SourceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var isIff = input.Key.ReturnType == GstReturnType.Iff;
        var classified = Gstr1RowClassifier.Classify(input);
        var scopedDocs = isIff
            ? classified.Where(doc => doc.IsRegisteredBuyer).ToArray()
            : classified;

        var b2b = Gstr1B2bSectionBuilder.Build(scopedDocs);
        var cdnr = Gstr1CreditNoteSectionBuilder.BuildCdnr(scopedDocs);
        IReadOnlyList<Gstr1B2clInvoice> b2cl = isIff ? [] : Gstr1B2cSectionBuilder.BuildB2cl(scopedDocs);
        IReadOnlyList<Gstr1B2csRow> b2cs = isIff ? [] : Gstr1B2cSectionBuilder.BuildB2cs(scopedDocs);
        IReadOnlyList<Gstr1CreditNote> cdnur = isIff ? [] : Gstr1CreditNoteSectionBuilder.BuildCdnur(scopedDocs);
        IReadOnlyList<Gstr1NilRow> exemp = isIff ? [] : Gstr1ExemptSectionBuilder.Build(scopedDocs);
        var (hsnB2b, hsnB2c) = isIff
            ? (Array.Empty<Gstr1HsnRow>(), Array.Empty<Gstr1HsnRow>())
            : Gstr1HsnSectionBuilder.Build(scopedDocs);
        var docsResult = isIff
            ? new Gstr1DocumentsBuildResult([], 0, [])
            : Gstr1DocumentsSectionBuilder.Build(scopedDocs, input.ExpiredLeases);

        var checklist = Gstr1ChecklistBuilder.Build(input, scopedDocs, docsResult);
        var totals = ComputeTotals(scopedDocs, b2b, b2cl, b2cs, cdnr, cdnur);
        var carriedForwardCount = scopedDocs.Count(doc => !doc.IsCancelled && doc.CarriedForwardFrom.HasValue);

        // GST portal fp (MMYYYY) uses the return's end month (the single month for Monthly/IFF,
        // and the third month of the quarter for Quarterly GSTR-1).
        var fp = input.Key.PeriodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture);

        return new Gstr1Report(
            input.Key.ReturnType,
            input.Key.PeriodKind,
            input.Key.PeriodStart,
            input.Key.PeriodEnd,
            fp,
            input.Key.Gstin,
            input.FilingFrequency,
            carriedForwardCount,
            input.ChecklistFacts.UnprojectedSalesCount,
            totals,
            b2b,
            b2cl,
            b2cs,
            cdnr,
            cdnur,
            exemp,
            hsnB2b,
            hsnB2c,
            docsResult.Series,
            checklist);
    }

    private static Gstr1Totals ComputeTotals(
        IReadOnlyList<ClassifiedGstr1Document> scopedDocs,
        IReadOnlyList<Gstr1B2bInvoice> b2b,
        IReadOnlyList<Gstr1B2clInvoice> b2cl,
        IReadOnlyList<Gstr1B2csRow> b2cs,
        IReadOnlyList<Gstr1CreditNote> cdnr,
        IReadOnlyList<Gstr1CreditNote> cdnur)
    {
        var taxable = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.TaxableValue))
            + b2cl.Sum(decimal (Gstr1B2clInvoice i) => i.Items.Sum(x => x.TaxableValue))
            + b2cs.Sum(r => r.TaxableValue)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.TaxableValue))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.TaxableValue));

        var igst = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.Igst))
            + b2cl.Sum(decimal (Gstr1B2clInvoice i) => i.Items.Sum(x => x.Igst))
            + b2cs.Sum(r => r.Igst)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Igst))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Igst));

        var cgst = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.Cgst))
            + b2cs.Sum(r => r.Cgst)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cgst))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cgst));

        var sgst = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.SgstUtgst))
            + b2cs.Sum(r => r.SgstUtgst)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.SgstUtgst))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.SgstUtgst));

        var cess = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.Cess))
            + b2cl.Sum(decimal (Gstr1B2clInvoice i) => i.Items.Sum(x => x.Cess))
            + b2cs.Sum(r => r.Cess)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cess))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cess));

        var documentCount = scopedDocs.Count(doc => !doc.IsCancelled && !doc.AlreadyReportedInIff);
        return new Gstr1Totals(taxable, igst, cgst, sgst, cess, documentCount);
    }
}
