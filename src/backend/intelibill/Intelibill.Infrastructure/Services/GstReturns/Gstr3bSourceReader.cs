using Intelibill.Shared.Web.Persistence;
using System.Data;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class Gstr3bSourceReader(
    ApplicationDbContext db, Gstr1ReportLoader gstr1, IGstr2bItcReadModel gstr2b, IBusinessClock clock) : IGstr3bSourceReader
{

    public async Task<Gstr3bSources> ReadAsync(GstReturnPeriodKey key, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            // A second prepare for this GSTIN must see credits already frozen by the first one.
            const long seed = 41874693;
            var registration = $"{key.ShopId:N}/{key.Gstin}";
            // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({registration}, {seed}))", ct);
            return await ReadSnapshotAsync(key, ct);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await db.SetReadOnlyAsync(ct);
        return await ReadSnapshotAsync(key, ct);
    }

    private async Task<Gstr3bSources> ReadSnapshotAsync(GstReturnPeriodKey key, CancellationToken ct)
    {
        var timeZone = await db.Shops.AsNoTracking().Where(shop => shop.Id == key.ShopId)
            .Select(shop => shop.BusinessTimeZoneId).SingleAsync(ct);
        var period = await Periods(key).SingleOrDefaultAsync(item => item.PeriodStart == key.PeriodStart, ct);
        var outward = OutwardLines(key);
        var inward = InwardLines(key);
        var end = GstReturnMonth.Of(key.PeriodEnd);
        var statementKey = new Gstr2bPeriodKey(key.ShopId, key.Gstin, end);
        var comparison = await ReadOutwardComparisonAsync(key, ct);
        var books = await ReadOutwardAsync(outward, ct);
        var purchases = await ReadInwardAsync(inward, ct);
        var statement = await ReadInwardComparisonAsync(key, statementKey, ct);
        var voidedClaims = await ReadVoidedClaimReversalsAsync(key, inward, ct);
        var rcmDocuments = await ReadRcmDocumentsAsync(key, end, ct);
        var cases = await ReadCaseEvidenceAsync(key, inward, statementKey, statement.Statement is not null, ct);
        IReadOnlyList<Gstr3bAdjustment> adjustments = period is null ? [] : await db.Gstr3bAdjustments.AsNoTracking()
            .Where(item => item.ShopId == key.ShopId && item.ReturnPeriodId == period.Id)
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync(ct);
        var offsetSources = adjustments.Where(item => item.RcmDocumentId.HasValue)
            .Select(item => item.RcmDocumentId!.Value).Distinct().ToArray();
        var rcmCaps = period is null ? [] : await ReadRcmClaimCapsAsync(key, period.Id, end, offsetSources, ct);
        var classReview = await outward.Where(line => line.NeedsClassReview)
            .Select(line => new { line.DocKind, line.DocNumber }).Distinct().CountAsync(ct);
        return new Gstr3bSources(period, clock.Today(timeZone), books, purchases, comparison.Source,
            statement, cases, adjustments, comparison.MissingDocuments, comparison.MissingHsn, classReview, rcmDocuments, rcmCaps,
            voidedClaims);
    }

    private IQueryable<GstReturnPeriod> Periods(GstReturnPeriodKey key) =>
        db.GstReturnPeriods.AsNoTracking().Where(period => period.ShopId == key.ShopId
            && period.Gstin == key.Gstin && period.ReturnType == GstReturnType.Gstr3b);

    private IQueryable<GstOutwardLine> OutwardLines(GstReturnPeriodKey key)
    {
        var start = GstReturnMonth.Of(key.PeriodStart).Value;
        var end = GstReturnMonth.Of(key.PeriodEnd).Value;
        return db.GstOutwardLines.AsNoTracking().Where(line => line.ShopId == key.ShopId && line.Gstin == key.Gstin
            && line.SellerTaxRegime == TaxRegime.Regular && line.ReturnPeriod >= start && line.ReturnPeriod <= end);
    }

    private IQueryable<GstInwardLine> InwardLines(GstReturnPeriodKey key)
    {
        var start = GstReturnMonth.Of(key.PeriodStart).Value;
        var end = GstReturnMonth.Of(key.PeriodEnd).Value;
        return db.GstInwardLines.AsNoTracking().Where(line => line.ShopId == key.ShopId && line.RecipientGstin == key.Gstin
            && line.RecipientTaxRegime == TaxRegime.Regular && line.ReturnPeriod >= start && line.ReturnPeriod <= end);
    }

    private static async Task<IReadOnlyList<Gstr3bOutward>> ReadOutwardAsync(IQueryable<GstOutwardLine> lines, CancellationToken ct) =>
        await lines.Where(line => !line.NeedsClassReview)
            .GroupBy(line => new
            {
                line.SupplyClass,
                Taxable = line.SupplyClass == GstSupplyClass.Taxable && line.RatePercent > 0,
                line.ReverseCharge,
                Pos = line.IsInterstate ? line.PlaceOfSupply : string.Empty,
                line.BuyerRegType,
            })
            .Select(group => new Gstr3bOutward(group.Key.SupplyClass, group.Key.Taxable, group.Key.ReverseCharge,
                group.Key.Pos, group.Key.BuyerRegType,
                new Gstr3bAmounts(group.Sum(line => line.TaxableValue), group.Sum(line => line.Igst),
                    group.Sum(line => line.Cgst), group.Sum(line => line.SgstUtgst), group.Sum(line => line.Cess))))
            .ToListAsync(ct);

    private static async Task<IReadOnlyList<Gstr3bInward>> ReadInwardAsync(IQueryable<GstInwardLine> lines, CancellationToken ct) =>
        await lines.GroupBy(line => new
        {
            line.SupplyClass,
            line.SupplierRegType,
            line.IsInterstate,
            line.ReverseCharge,
            line.ItcEligibility,
        })
            .Select(group => new Gstr3bInward(group.Key.SupplyClass, group.Key.SupplierRegType, group.Key.IsInterstate,
                group.Key.ReverseCharge, group.Key.ItcEligibility,
                new Gstr3bAmounts(group.Sum(line => line.TaxableValue), group.Sum(line => line.Igst),
                    group.Sum(line => line.Cgst), group.Sum(line => line.SgstUtgst), group.Sum(line => line.Cess))))
            .ToListAsync(ct);
}
