using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr1;

public sealed class Gstr1SectionBuilderTests
{
    private const string SellerGstin = "29ABCDE1234F1Z5";
    private const string BuyerGstin = "29ZZZZZ2002Q1ZY";
    private const string InterBuyerGstin = "27ZZZZZ2002Q1Z2";

    [Fact]
    public void Assemble_RoutesB2bB2clB2csCdnrCdnurExempHsnAndDocsCorrectly()
    {
        var periodStart = new DateOnly(2026, 11, 1);
        var periodEnd = new DateOnly(2026, 11, 30);
        var key = new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Gstr1, GstPeriodKind.Month, periodStart, periodEnd);

        var rows = new List<Gstr1OutwardRow>
        {
            // B2B multi-rate invoice
            MakeRow("A/2627/000001", new(2026, 11, 3), BuyerGstin, "29", false, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 2m, 18m, 1000m, 0m, 90m, 90m, 1730m),
            MakeRow("A/2627/000001", new(2026, 11, 3), BuyerGstin, "29", false, 2,
                GstSupplyClass.Taxable, "4820", "NOS", 1m, 5m, 500m, 0m, 12.50m, 12.50m, 1730m),
            MakeRow("A/2627/000001", new(2026, 11, 3), BuyerGstin, "29", false, 3,
                GstSupplyClass.Exempt, "0401", "NOS", 1m, 0m, 25m, 0m, 0m, 0m, 1730m),

            // B2CL interstate > 1,00,000
            MakeRow("A/2627/000002", new(2026, 11, 5), null, "33", true, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 120_000m, 21_600m, 0m, 0m, 141_600m),

            // B2CS intrastate + service
            MakeRow("A/2627/000003", new(2026, 11, 6), null, "29", false, 1,
                GstSupplyClass.Taxable, "998719", "NA", 1m, 18m, 1000m, 0m, 90m, 90m, 1180m),

            // Unregistered non-B2CL credit note -> nets into B2CS & reduces HSN B2C
            MakeCreditNoteRow("CN/2627/000001", new(2026, 11, 10), "A/2627/000003", new(2026, 11, 6),
                null, "29", false, 1, GstSupplyClass.Taxable, "998719", "NA", -1m, 18m, -200m, 0m, -18m, -18m, -236m),

            // Registered credit note -> CDNR
            MakeCreditNoteRow("CN/2627/000002", new(2026, 11, 12), "A/2627/000001", new(2026, 11, 3),
                BuyerGstin, "29", false, 1, GstSupplyClass.Taxable, "8471", "NOS", -1m, 18m, -500m, 0m, -45m, -45m, -590m),

            // Unregistered B2CL credit note -> CDNUR
            MakeCreditNoteRow("CN/2627/000003", new(2026, 11, 14), "A/2627/000002", new(2026, 11, 5),
                null, "33", true, 1, GstSupplyClass.Taxable, "8471", "NOS", -1m, 18m, -120_000m, -21_600m, 0m, 0m, -141_600m),

            // Cancelled credit note -> excluded from CDNR, counted as cancel in Table 13
            MakeCreditNoteRow("CN/2627/000004", new(2026, 11, 15), "A/2627/000001", new(2026, 11, 3),
                BuyerGstin, "29", false, 1, GstSupplyClass.Taxable, "8471", "NOS", -1m, 18m, -100m, 0m, -9m, -9m, -118m),
            MakeCreditNoteRow("CN/2627/000004", new(2026, 11, 15), "A/2627/000001", new(2026, 11, 3),
                BuyerGstin, "29", false, 1, GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 100m, 0m, 9m, 9m, 118m,
                entryKind: GstLedgerEntryKind.Cancellation),
        };

        var input = new Gstr1SourceInput(
            key,
            GstFilingFrequency.Monthly,
            Today: new DateOnly(2026, 12, 5),
            MinimumHsnDigits: 4,
            rows,
            ExpiredLeases: [new Gstr1ExpiredLeaseFact("OF", "OF/2627/", 2026, 6, 1, 50, 12)],
            EmptyFacts());

        var report = Gstr1ReportAssembler.Assemble(input);

        Assert.Equal("112026", report.Fp);
        var b2bInvoice = Assert.Single(report.B2b);
        Assert.Equal(2, b2bInvoice.Items.Count);
        Assert.Single(report.B2cl);
        var b2cs = Assert.Single(report.B2cs);
        Assert.Equal(800m, b2cs.TaxableValue);
        Assert.Equal(72m, b2cs.Cgst);
        Assert.Equal(72m, b2cs.SgstUtgst);

        AssertCreditNoteReport(report);
    }

    private static void AssertCreditNoteReport(Gstr1Report report)
    {
        var cdnr = Assert.Single(report.Cdnr);
        Assert.Equal("CN/2627/000002", cdnr.NoteNumber);
        Assert.Equal(500m, cdnr.Items[0].TaxableValue);

        var cdnur = Assert.Single(report.Cdnur);
        Assert.Equal("B2CL", cdnur.SupplyCategory);
        Assert.Equal("CN/2627/000003", cdnur.NoteNumber);

        var exemp = Assert.Single(report.Exemp);
        Assert.Equal("INTRAB2B", exemp.SupplyType);
        Assert.Equal(25m, exemp.Exempt);

        var hsnService = Assert.Single(report.HsnB2c, h => h.HsnSac == "998719");
        Assert.Equal("NA", hsnService.Uqc);
        Assert.Equal(0m, hsnService.Quantity);
        Assert.Equal(800m, hsnService.TaxableValue);

        var hsnB2b8471 = Assert.Single(report.HsnB2b, h => h.HsnSac == "8471");
        Assert.Equal(1m, hsnB2b8471.Quantity);
        Assert.Equal(500m, hsnB2b8471.TaxableValue);

        var cnDoc = Assert.Single(report.Docs, d => d.DocNum == 5);
        Assert.Equal(4, cnDoc.TotalCount);
        Assert.Equal(1, cnDoc.CancelledCount);
        Assert.Equal(3, cnDoc.NetIssuedCount);

        var leaseDoc = Assert.Single(report.Docs, d => d.Series == "OF");
        Assert.Equal("OF/2627/000013", leaseDoc.From);
        Assert.Equal(38, leaseDoc.TotalCount);
        Assert.Equal(38, leaseDoc.CancelledCount);
        Assert.Equal(0, leaseDoc.NetIssuedCount);
    }

    [Fact]
    public void Assemble_SeriesSharedWithAnOpenLease_ReportsUnexplainedNumbersAsGapsNotCancelled()
    {
        var rows = Invoices("A/2627/", 101, 110).Concat(Invoices("A/2627/", 301, 320)).ToArray();

        var report = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            MonthKey(11), GstFilingFrequency.Monthly, new DateOnly(2026, 12, 5), 4, rows, [], EmptyFacts()));

        var series = Assert.Single(report.Docs);
        Assert.Equal("A/2627/000101", series.From);
        Assert.Equal("A/2627/000320", series.To);
        Assert.Equal(30, series.TotalCount);
        Assert.Equal(0, series.CancelledCount);
        Assert.Equal(30, series.NetIssuedCount);
        var gaps = Assert.Single(report.Checklist, c => c.Code == Gstr1ChecklistCodes.NumberingGaps);
        Assert.Equal(Gstr1ChecklistSeverity.Warning, gaps.Severity);
    }

    [Fact]
    public void Assemble_LeaseExpiringThisMonth_CountsOnlyItsUnusedTailAsCancelled()
    {
        var rows = Invoices("A/2627/", 111, 140, returnPeriod: 202612).ToArray();
        Gstr1ExpiredLeaseFact[] leases = [new("A", "A/2627/", 2026, 6, 101, 300, 40)];

        var report = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            MonthKey(12), GstFilingFrequency.Monthly, new DateOnly(2027, 1, 5), 4, rows, leases, EmptyFacts()));

        var series = Assert.Single(report.Docs);
        Assert.Equal("A/2627/000111", series.From);
        Assert.Equal("A/2627/000300", series.To);
        Assert.Equal(190, series.TotalCount);
        Assert.Equal(160, series.CancelledCount);
        Assert.Equal(30, series.NetIssuedCount);
        Assert.DoesNotContain(report.Checklist, c => c.Code == Gstr1ChecklistCodes.NumberingGaps);
    }

    private static GstReturnPeriodKey MonthKey(int month)
    {
        var start = new DateOnly(2026, month, 1);
        return new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Gstr1, GstPeriodKind.Month, start, start.AddMonths(1).AddDays(-1));
    }

    private static IEnumerable<Gstr1OutwardRow> Invoices(string prefix, int first, int last, int returnPeriod = 202611)
    {
        var date = new DateOnly(returnPeriod / 100, returnPeriod % 100, 3);
        return Enumerable.Range(first, last - first + 1).Select(counter => MakeRow(
            $"{prefix}{counter:D6}", date, null, "29", false, 1,
            GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 100m, 0m, 9m, 9m, 118m, returnPeriod: returnPeriod));
    }

    [Fact]
    public void Assemble_QrmpIffAndQuarterlyResidual_NeverDoubleReportsFiledIffMonth()
    {
        var rows = new[]
        {
            MakeRow("A/2627/000001", new(2026, 10, 3), BuyerGstin, "29", false, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 100m, 0m, 9m, 9m, 118m, returnPeriod: 202610),
            MakeRow("A/2627/000002", new(2026, 10, 4), null, "29", false, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 200m, 0m, 18m, 18m, 236m, returnPeriod: 202610),
            MakeRow("A/2627/000003", new(2026, 12, 5), InterBuyerGstin, "27", true, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 300m, 54m, 0m, 0m, 354m, returnPeriod: 202612),
        };

        var iffKey = new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Iff, GstPeriodKind.Month,
            new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31));
        var iffReport = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            iffKey, GstFilingFrequency.Quarterly, new DateOnly(2026, 11, 5), 4,
            [rows[0], rows[1]], [], EmptyFacts()));

        Assert.Equal("102026", iffReport.Fp);
        Assert.Single(iffReport.B2b);
        Assert.Empty(iffReport.B2cs);
        Assert.Empty(iffReport.HsnB2b);
        Assert.Empty(iffReport.Docs);

        var qKey = new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Gstr1, GstPeriodKind.Quarter,
            new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31));
        var factsWithFiledIff = EmptyFacts() with { FiledIffMonths = new HashSet<int> { 202610 } };
        var qReport = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            qKey, GstFilingFrequency.Quarterly, new DateOnly(2027, 1, 5), 4,
            rows, [], factsWithFiledIff));

        Assert.Equal("122026", qReport.Fp);
        var qB2b = Assert.Single(qReport.B2b);
        Assert.Equal("A/2627/000003", qB2b.InvoiceNumber);
        var qB2cs = Assert.Single(qReport.B2cs);
        Assert.Equal(200m, qB2cs.TaxableValue);
        // Table 12 HSN still covers the whole quarter including M1 B2B.
        Assert.Equal(400m, Assert.Single(qReport.HsnB2b).TaxableValue);
        Assert.Equal(200m, Assert.Single(qReport.HsnB2c).TaxableValue);
    }

    [Fact]
    public void Assemble_SurfacesAllTwelveChecklistCodesWithExpectedSeverities()
    {
        var key = new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Gstr1, GstPeriodKind.Month,
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        var rows = new[]
        {
            // Missing HSN, invalid buyer GSTIN, NeedsClassReview, carried forward from Nov, wrong seller GSTIN
            MakeRow("A/2627/000001", new(2026, 11, 20), "29INVALID0000Z9", "29", false, 1,
                GstSupplyClass.Exempt, "", "NOS", 1m, 0m, 100m, 0m, 0m, 0m, 100m,
                returnPeriod: 202612, needsClassReview: true, sellerGstin: "27ABCDE1234F1Z2"),
            // Numbering gap: jumps from 000001 to 000005
            MakeRow("A/2627/000005", new(2026, 12, 5), null, "29", false, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 100m, 0m, 9m, 9m, 118m, returnPeriod: 202612),
            // Credit note past 30 Nov following FY 2025-26 (deadline 2026-11-30)
            MakeCreditNoteRow("CN/2627/000001", new(2026, 12, 2), "A/2526/000010", new(2025, 8, 10),
                null, "29", false, 1, GstSupplyClass.Taxable, "8471", "NOS", -1m, 18m, -50m, 0m, -4.50m, -4.50m, -59m,
                returnPeriod: 202612),
        };

        var facts = new Gstr1ChecklistFacts(
            SnapshotlessSaleCount: 2,
            SnapshotlessSaleSamples: ["OFF-1", "OFF-2"],
            UnprojectedSalesCount: 1,
            UnprojectedSaleSamples: ["A/2627/000009"],
            RefusedSupplyCount: 1,
            RefusedSupplySamples: ["OFF-3"],
            PreviousPeriodNotFiled: true,
            FiledIffMonths: new HashSet<int>(),
            OriginalInvoicesByNumber: new Dictionary<string, Gstr1OriginalInvoiceInfo>(),
            CustomerNamesBySaleId: new Dictionary<Guid, string>(),
            CustomerNamesByReturnId: new Dictionary<Guid, string>());

        var report = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            key, GstFilingFrequency.Monthly, Today: new DateOnly(2026, 12, 15), 4, rows, [], facts));

        var byCode = report.Checklist.ToDictionary(c => c.Code, StringComparer.Ordinal);
        Assert.Equal(12, byCode.Count);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, byCode[Gstr1ChecklistCodes.SnapshotlessSales].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, byCode[Gstr1ChecklistCodes.UnprojectedSales].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, byCode[Gstr1ChecklistCodes.MissingHsn].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, byCode[Gstr1ChecklistCodes.InvalidBuyerGstin].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, byCode[Gstr1ChecklistCodes.PeriodNotEnded].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, byCode[Gstr1ChecklistCodes.GstinChangedInPeriod].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Warning, byCode[Gstr1ChecklistCodes.NeedsClassReview].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Warning, byCode[Gstr1ChecklistCodes.CreditNoteTimeLimit].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Warning, byCode[Gstr1ChecklistCodes.NumberingGaps].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Warning, byCode[Gstr1ChecklistCodes.PreviousPeriodNotFiled].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Info, byCode[Gstr1ChecklistCodes.CarriedForward].Severity);
        Assert.Equal(Gstr1ChecklistSeverity.Info, byCode[Gstr1ChecklistCodes.RefusedSupplyTypes].Severity);
    }

    [Fact]
    public void Assemble_FlagsInvalidBuyerGstin_WhenBuyerGstinEqualsSellerGstin()
    {
        var key = new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Gstr1, GstPeriodKind.Month,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        var rows = new[]
        {
            MakeRow("A/2627/000010", new(2026, 11, 5), SellerGstin, "29", false, 1,
                GstSupplyClass.Taxable, "8471", "NOS", 1m, 18m, 100m, 0m, 9m, 9m, 118m),
        };

        var report = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            key, GstFilingFrequency.Monthly, Today: new DateOnly(2026, 12, 5), 4, rows, [], EmptyFacts()));

        var item = Assert.Single(report.Checklist, c => c.Code == Gstr1ChecklistCodes.InvalidBuyerGstin);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, item.Severity);
        Assert.Equal(1, item.Count);
        Assert.Equal(["A/2627/000010"], item.Samples);
    }

    [Fact]
    public void Assemble_ExemptsNonGstLinesFromMissingHsnChecklist_WhileFlaggingOtherSupplyClasses()
    {
        var key = new GstReturnPeriodKey(
            Guid.NewGuid(), SellerGstin, GstReturnType.Gstr1, GstPeriodKind.Month,
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        var allowedMixedRows = new[]
        {
            MakeRow("GQ/2627/000006", new(2026, 12, 7), null, "29", false, 1,
                GstSupplyClass.NilRated, "100190", "NOS", 1m, 0m, 200m, 0m, 0m, 0m, 600m, returnPeriod: 202612),
            MakeRow("GQ/2627/000006", new(2026, 12, 7), null, "29", false, 2,
                GstSupplyClass.Exempt, "100290", "NOS", 1m, 0m, 200m, 0m, 0m, 0m, 600m, returnPeriod: 202612),
            MakeRow("GQ/2627/000006", new(2026, 12, 7), null, "29", false, 3,
                GstSupplyClass.NonGst, null, "NOS", 1m, 0m, 200m, 0m, 0m, 0m, 600m, returnPeriod: 202612),
        };

        var cleanReport = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            key, GstFilingFrequency.Monthly, Today: new DateOnly(2027, 1, 5), MinimumHsnDigits: 6,
            allowedMixedRows, [], EmptyFacts()));

        Assert.DoesNotContain(cleanReport.Checklist, c => c.Code == Gstr1ChecklistCodes.MissingHsn);
        var exemp = Assert.Single(cleanReport.Exemp);
        Assert.Equal(200m, exemp.NilRated);
        Assert.Equal(200m, exemp.Exempt);
        Assert.Equal(200m, exemp.NonGst);

        var rowsWithMissingExemptHsn = allowedMixedRows.Append(
            MakeRow("GQ/2627/000007", new(2026, 12, 8), null, "29", false, 1,
                GstSupplyClass.Exempt, null, "NOS", 1m, 0m, 100m, 0m, 0m, 0m, 100m, returnPeriod: 202612))
            .ToArray();

        var flaggedReport = Gstr1ReportAssembler.Assemble(new Gstr1SourceInput(
            key, GstFilingFrequency.Monthly, Today: new DateOnly(2027, 1, 5), MinimumHsnDigits: 6,
            rowsWithMissingExemptHsn, [], EmptyFacts()));

        var missingHsn = Assert.Single(flaggedReport.Checklist, c => c.Code == Gstr1ChecklistCodes.MissingHsn);
        Assert.Equal(Gstr1ChecklistSeverity.Blocking, missingHsn.Severity);
        Assert.Equal(1, missingHsn.Count);
        Assert.Equal(["GQ/2627/000007"], missingHsn.Samples);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static Gstr1OutwardRow MakeRow(
        string docNumber,
        DateOnly docDate,
        string? buyerGstin,
        string pos,
        bool isInterstate,
        int lineNumber,
        GstSupplyClass supplyClass,
        string? hsn,
        string uqc,
        decimal qty,
        decimal rate,
        decimal taxable,
        decimal igst,
        decimal cgst,
        decimal sgst,
        decimal invoiceValue,
        int returnPeriod = 202611,
        bool needsClassReview = false,
        string sellerGstin = SellerGstin) =>
#pragma warning restore IB1004
        new(
            Guid.NewGuid(),
            sellerGstin,
            GstDocumentKind.Invoice,
            GstLedgerEntryKind.Original,
            null,
            InvoiceDocumentType.TaxInvoice,
            docNumber[..docNumber.IndexOf('/')],
            docNumber,
            docDate,
            returnPeriod,
            FiscalYear.ForBusinessDate(docDate).StartYear,
            Guid.NewGuid(),
            null,
            null,
            null,
            buyerGstin,
            pos,
            buyerGstin is null ? GstBuyerRegistrationType.Unregistered : GstBuyerRegistrationType.Regular,
            pos,
            isInterstate,
            false,
            lineNumber,
            supplyClass,
            needsClassReview,
            hsn,
            uqc,
            qty,
            rate,
            taxable,
            igst,
            cgst,
            sgst,
            0m,
            false,
            invoiceValue);

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static Gstr1OutwardRow MakeCreditNoteRow(
        string docNumber,
        DateOnly docDate,
        string origNumber,
        DateOnly origDate,
        string? buyerGstin,
        string pos,
        bool isInterstate,
        int lineNumber,
        GstSupplyClass supplyClass,
        string? hsn,
        string uqc,
        decimal qty,
        decimal rate,
        decimal taxable,
        decimal igst,
        decimal cgst,
        decimal sgst,
        decimal invoiceValue,
        GstLedgerEntryKind entryKind = GstLedgerEntryKind.Original,
        int returnPeriod = 202611) =>
#pragma warning restore IB1004
        new(
            Guid.NewGuid(),
            SellerGstin,
            GstDocumentKind.CreditNote,
            entryKind,
            entryKind == GstLedgerEntryKind.Cancellation ? Guid.NewGuid() : null,
            InvoiceDocumentType.TaxInvoice,
            docNumber[..docNumber.IndexOf('/')],
            docNumber,
            docDate,
            returnPeriod,
            FiscalYear.ForBusinessDate(docDate).StartYear,
            null,
            Guid.NewGuid(),
            origNumber,
            origDate,
            buyerGstin,
            pos,
            buyerGstin is null ? GstBuyerRegistrationType.Unregistered : GstBuyerRegistrationType.Regular,
            pos,
            isInterstate,
            false,
            lineNumber,
            supplyClass,
            false,
            hsn,
            uqc,
            qty,
            rate,
            taxable,
            igst,
            cgst,
            sgst,
            0m,
            false,
            invoiceValue);

    private static Gstr1ChecklistFacts EmptyFacts() =>
        new(
            0, [], 0, [], 0, [], false,
            new HashSet<int>(),
            new Dictionary<string, Gstr1OriginalInvoiceInfo>(),
            new Dictionary<Guid, string>(),
            new Dictionary<Guid, string>());
}
