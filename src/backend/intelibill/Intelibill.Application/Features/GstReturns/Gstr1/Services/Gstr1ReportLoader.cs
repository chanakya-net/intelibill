using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

public sealed record LoadedGstr1Report(
    GstReturnPeriodKey Key,
    GstFilingFrequency FilingFrequency,
    DateOnly Today,
    GstReturnPeriod? Period,
    Gstr1Report Report,
    string CanonicalJson,
    string FiguresHash);

/// <summary>
/// Resolves a shop's GST return period, enforces bounded source-row budgets under a repeatable-read
/// snapshot (or the caller's active prepare/file transaction), and assembles + hashes the GSTR-1 / IFF report.
/// </summary>
public sealed class Gstr1ReportLoader(
    IShopRepository shopRepository,
    IGstFilingProfileReader filingProfileReader,
    IGstReturnPeriodRepository periodRepository,
    IGstReturnReadStore readStore,
    IGstr1JsonRenderer jsonRenderer,
    IBusinessClock businessClock)
{
    public async Task<ErrorOr<LoadedGstr1Report>> LoadAsync(
        Guid shopId,
        GstReturnType returnType,
        DateOnly periodStart,
        string formatLabel,
        CancellationToken cancellationToken,
        bool useCurrentTransaction = false)
    {
        if (returnType is not (GstReturnType.Gstr1 or GstReturnType.Iff))
        {
            return AppErrors.GstReturn.ReturnTypeInvalid;
        }

        if (periodStart.Day != 1)
        {
            return AppErrors.GstReturn.PeriodInvalid;
        }

        var shop = await shopRepository.GetByIdAsync(shopId, cancellationToken);
        if (shop is null)
        {
            return AppErrors.Shop.ShopNotFound;
        }

        var gstin = shop.TaxRegime == TaxRegime.Regular ? Gstin.Normalize(shop.GstNumber) : null;
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return AppErrors.GstReturn.NotRegularTaxpayer;
        }

        var profile = await filingProfileReader.InForceOnAsync(shopId, periodStart, cancellationToken);
        var frequency = profile?.FilingFrequency ?? GstFilingFrequency.Monthly;
        if (!GstReturnPeriodRules.IsApplicable(returnType, frequency, periodStart))
        {
            return AppErrors.GstReturn.NotApplicable;
        }

        var kind = GstReturnPeriodRules.PeriodKindFor(returnType, frequency);
        var periodEnd = GstReturnPeriodRules.PeriodEndOf(kind, periodStart);
        var key = new GstReturnPeriodKey(shopId, gstin, returnType, kind, periodStart, periodEnd);
        var today = businessClock.Today(shop.BusinessTimeZoneId);

        var period = await periodRepository.GetAsync(shopId, gstin, returnType, periodStart, cancellationToken);
        if (period?.Status == GstReturnStatus.Filed
            && !string.IsNullOrWhiteSpace(period.FiledFiguresJson)
            && !string.IsNullOrWhiteSpace(period.FiledHash))
        {
            var filedReport = Gstr1FiledSnapshotParser.Parse(period, frequency);
            return new LoadedGstr1Report(
                key,
                frequency,
                today,
                period,
                filedReport,
                period.FiledFiguresJson,
                period.FiledHash);
        }

        var minHsnDigits = HsnDigitRule.MinimumDigits(profile?.TurnoverBand, shop.EInvoiceStatus);
        await using var snapshot = useCurrentTransaction
            ? readStore.UseCurrentTransaction()
            : await readStore.OpenSnapshotAsync(cancellationToken);
        return await AssembleFromSnapshotAsync(
            snapshot,
            new ReportScope(key, frequency, today, minHsnDigits),
            period,
            formatLabel,
            cancellationToken);
    }

#pragma warning disable CA1062 // An explicit null guard on key would change exception behavior.
    public async Task<ErrorOr<LoadedGstr1Report>> LoadInCurrentTransactionAsync(
        GstReturnPeriodKey key,
        CancellationToken cancellationToken)
    {
        var shop = await shopRepository.GetByIdAsync(key.ShopId, cancellationToken);
        if (shop is null)
        {
            return AppErrors.Shop.ShopNotFound;
        }

        var profile = await filingProfileReader.InForceOnAsync(key.ShopId, key.PeriodStart, cancellationToken);
        var frequency = profile?.FilingFrequency ?? GstFilingFrequency.Monthly;
        var today = businessClock.Today(shop.BusinessTimeZoneId);
        var minHsnDigits = HsnDigitRule.MinimumDigits(profile?.TurnoverBand, shop.EInvoiceStatus);

        await using var snapshot = readStore.UseCurrentTransaction();
        return await AssembleFromSnapshotAsync(
            snapshot,
            new ReportScope(key, frequency, today, minHsnDigits),
            period: null,
            formatLabel: "json",
            cancellationToken);
    }
#pragma warning restore CA1062

    private readonly record struct ReportScope(
        GstReturnPeriodKey Key,
        GstFilingFrequency Frequency,
        DateOnly Today,
        int MinHsnDigits);

    private async Task<ErrorOr<LoadedGstr1Report>> AssembleFromSnapshotAsync(
        IGstReturnReadSnapshot snapshot,
        ReportScope reportScope,
        GstReturnPeriod? period,
        string formatLabel,
        CancellationToken cancellationToken)
    {
        var (key, frequency, today, minHsnDigits) = reportScope;

        var coveredMonths = GstReturnPeriodRules
            .CoveredMonths(key.PeriodKind, key.PeriodStart)
            .Select(m => GstReturnMonth.Of(m).Value)
            .ToArray();

        if (coveredMonths.Length > 3)
        {
            return AppErrors.GstReturn.PeriodTooLong;
        }

        var totalRows = await snapshot.CountOutwardRowsAsync(key.ShopId, coveredMonths, cancellationToken);
        if (totalRows > ExportReadLimits.StatutoryReturnRows)
        {
            return AppErrors.Export.ReadLimitExceeded(
                ExportReadLimits.StatutoryReturnRows,
                totalRows,
                "gstr1",
                formatLabel);
        }

        var rows = await ReadAllRowsPagedAsync(snapshot, key.ShopId, coveredMonths, cancellationToken);
        var expiredLeases = key.ReturnType == GstReturnType.Gstr1
            ? await snapshot.ReadExpiredLeasesAsync(key.ShopId, key.PeriodStart, key.PeriodEnd, cancellationToken)
            : [];
        var facts = await snapshot.ReadChecklistFactsAsync(key, frequency, rows, cancellationToken);

        var input = new Gstr1SourceInput(
            key,
            frequency,
            today,
            minHsnDigits,
            rows,
            expiredLeases,
            facts);
        var report = Gstr1ReportAssembler.Assemble(input);
        var rendered = jsonRenderer.Render(report);

        return new LoadedGstr1Report(
            key,
            frequency,
            today,
            period,
            report,
            rendered.CanonicalJson,
            rendered.FiguresHash);
    }

    private static async Task<List<Gstr1OutwardRow>> ReadAllRowsPagedAsync(
        IGstReturnReadSnapshot snapshot,
        Guid shopId,
        IReadOnlyList<int> coveredMonths,
        CancellationToken cancellationToken)
    {
        var all = new List<Gstr1OutwardRow>();
        Gstr1OutwardCursor? cursor = null;

        while (true)
        {
            var page = await snapshot.ReadOutwardRowsPageAsync(
                shopId,
                coveredMonths,
                cursor,
                ExportReadLimits.PageSize,
                cancellationToken);
            if (page.Count == 0)
            {
                break;
            }

            all.AddRange(page);
            if (page.Count < ExportReadLimits.PageSize)
            {
                break;
            }

            var last = page[^1];
            cursor = new Gstr1OutwardCursor(last.ReturnPeriod, last.Id);
        }

        return all;
    }
}
