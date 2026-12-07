using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class Gstr3bSourceReader
{
    private async Task<OutwardRead> ReadOutwardComparisonAsync(GstReturnPeriodKey key, CancellationToken ct)
    {
        var gstr1Result = await gstr1.LoadAsync(
            key.ShopId, GstReturnType.Gstr1, key.PeriodStart, "summary", ct, useCurrentTransaction: true);
        if (gstr1Result.IsError)
        {
            return await ReadMissingComparisonAsync(key, ct);
        }

        var gstr1Data = gstr1Result.Value;
        var report = gstr1Data.Report;
        if (report.Checklist.Any(item => item.Code == Gstr1ChecklistCodes.GstinChangedInPeriod))
        {
            return await ReadMissingComparisonAsync(key, ct);
        }
        var source = gstr1Data.Period?.Status == GstReturnStatus.Filed ? "Filed" : "Live";
        var allReports = new List<Gstr1Report> { report };
        if (key.PeriodKind == GstPeriodKind.Quarter)
        {
            var filedAt = gstr1Data.Period?.FiledAt;
            var filedIff = await db.GstReturnPeriods.AsNoTracking().Where(period => period.ShopId == key.ShopId
                && period.Gstin == key.Gstin && period.ReturnType == GstReturnType.Iff && period.Status == GstReturnStatus.Filed
                && period.PeriodStart >= key.PeriodStart && period.PeriodStart < key.PeriodStart.AddMonths(2)
                && (!filedAt.HasValue || period.FiledAt <= filedAt))
                .OrderBy(period => period.PeriodStart).ToListAsync(ct);
            allReports.AddRange(filedIff.Select(period => Gstr1FiledSnapshotParser.Parse(period, GstFilingFrequency.Quarterly)));
        }

        var missing = report.Checklist.Where(item => item.Code is Gstr1ChecklistCodes.SnapshotlessSales
            or Gstr1ChecklistCodes.UnprojectedSales).Sum(item => item.Count);
        var hsn = report.Checklist.Where(item => item.Code == Gstr1ChecklistCodes.MissingHsn).Sum(item => item.Count);
        if (source == "Filed")
        {
            (missing, hsn) = await ReadCurrentReadinessAsync(key, ct);
        }

        var state = key.Gstin[..2];
        var classes = await ReadBuyerClassesAsync(key, state, ct);
        return new(MapOutward(source, allReports, state, classes), missing, hsn);
    }

    private async Task<OutwardRead> ReadMissingComparisonAsync(GstReturnPeriodKey key, CancellationToken ct)
    {
        var (missing, hsn) = await ReadCurrentReadinessAsync(key, ct);
        return new(new Gstr3bOutwardComparison("Missing", default, 0, 0,
            new Dictionary<string, Gstr3bAmounts>(StringComparer.Ordinal), false), missing, hsn);
    }

    private async Task<(int MissingDocuments, int MissingHsn)> ReadCurrentReadinessAsync(GstReturnPeriodKey key, CancellationToken ct)
    {
        await using var snapshot = new GstReturnReadSnapshot(db, ownedTransaction: null);
        var documents = await snapshot.ReadSnapshotlessSalesAsync(key.ShopId, key.PeriodStart, key.PeriodEnd, ct);
        var unprojected = await snapshot.ReadUnprojectedSalesAsync(key.ShopId, key.PeriodStart, key.PeriodEnd, ct);
        var hsn = await OutwardLines(key).Where(line => line.SupplyClass == GstSupplyClass.Taxable
            && (line.HsnSac == null || line.HsnSac.Length < 4))
            .Select(line => new { line.DocKind, line.DocNumber }).Distinct().CountAsync(ct);
        return (documents.Count + unprojected.Count, hsn);
    }

    private static Gstr3bOutwardComparison MapOutward(
        string source, IReadOnlyList<Gstr1Report> reports, string state, ILookup<RegisteredDocument, GstBuyerRegistrationType> classes)
    {
        var b2b = reports.SelectMany(report => report.B2b).Where(invoice => !invoice.ReverseCharge).ToArray();
        var b2cl = reports.SelectMany(report => report.B2cl).ToArray();
        var b2cs = reports.SelectMany(report => report.B2cs).ToArray();
        var cdnr = reports.SelectMany(report => report.Cdnr).Where(note => !note.ReverseCharge).ToArray();
        var cdnur = reports.SelectMany(report => report.Cdnur).ToArray();
        var nil = reports.SelectMany(report => report.Exemp).ToArray();
        var taxable = Sum(b2b.SelectMany(invoice => invoice.Items).Concat(b2cl.SelectMany(invoice => invoice.Items)).Select(Amounts))
            + Sum(b2cs.Select(Amounts))
            - Sum(cdnr.SelectMany(note => note.Items).Concat(cdnur.SelectMany(note => note.Items)).Select(Amounts));
        var unregistered = b2cl.Where(row => row.PlaceOfSupply != state)
            .Select(row => (row.PlaceOfSupply, Amount: Sum(row.Items.Select(Amounts))))
            .Concat(b2cs.Where(row => row.SupplyType == "INTER").Select(row => (row.PlaceOfSupply, Amount: Amounts(row))))
            .Concat(cdnur.Where(row => row.PlaceOfSupply != state).Select(row =>
                (row.PlaceOfSupply, Amount: default(Gstr3bAmounts) - Sum(row.Items.Select(Amounts)))))
            .GroupBy(item => item.PlaceOfSupply, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => PosOnly(Sum(group.Select(item => item.Amount))), StringComparer.Ordinal);

        var registered = MapRegisteredPos(state, b2b, cdnr, classes);
        return new Gstr3bOutwardComparison(source, taxable, nil.Sum(row => row.NilRated + row.Exempt), nil.Sum(row => row.NonGst),
            unregistered, registered.Unavailable, registered.Amounts);
    }

    private static Gstr3bAmounts Amounts(Gstr1RateItem item) =>
        new(item.TaxableValue, item.Igst, item.Cgst, item.SgstUtgst, item.Cess);

    private static Gstr3bAmounts Amounts(Gstr1B2csRow row) =>
        new(row.TaxableValue, row.Igst, row.Cgst, row.SgstUtgst, row.Cess);

    private static Gstr3bAmounts PosOnly(Gstr3bAmounts amount) => new(amount.TaxableValue, amount.Igst, 0, 0, 0);

    private static Gstr3bAmounts Sum(IEnumerable<Gstr3bAmounts> amounts) =>
        amounts.Aggregate(default(Gstr3bAmounts), (sum, current) => sum + current);

    private sealed record OutwardRead(Gstr3bOutwardComparison Source, int MissingDocuments, int MissingHsn);
}
