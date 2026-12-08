using ErrorOr;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

public sealed record Gstr1OutwardCursor(int ReturnPeriod, Guid LastId);

public interface IGstReturnReadStore
{
    Task<IGstReturnReadSnapshot> OpenSnapshotAsync(CancellationToken cancellationToken);

    IGstReturnReadSnapshot UseCurrentTransaction();
}

public interface IGstReturnReadSnapshot : IAsyncDisposable
{
    Task<long> CountOutwardRowsAsync(
        Guid shopId,
        IReadOnlyList<int> returnPeriods,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Gstr1OutwardRow>> ReadOutwardRowsPageAsync(
        Guid shopId,
        IReadOnlyList<int> returnPeriods,
        Gstr1OutwardCursor? cursor,
        int pageSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Gstr1ExpiredLeaseFact>> ReadExpiredLeasesAsync(
        Guid shopId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken);

    Task<Gstr1ChecklistFacts> ReadChecklistFactsAsync(
        GstReturnPeriodKey key,
        GstFilingFrequency filingFrequency,
        IReadOnlyList<Gstr1OutwardRow> rows,
        CancellationToken cancellationToken);
}

public sealed record Gstr1RenderedJson(string CanonicalJson, string FiguresHash);

public interface IGstr1JsonRenderer
{
    Gstr1RenderedJson Render(Gstr1Report report);

    Task<string> WriteToStreamAsync(Gstr1Report report, Stream destination, CancellationToken cancellationToken = default);
}

public interface IGstr1ExcelRenderer
{
    byte[] Render(Gstr1Report report, CancellationToken cancellationToken);

    Task WriteToStreamAsync(Gstr1Report report, Stream destination, CancellationToken cancellationToken);
}

public interface IGstr1SummaryProvider
{
    Task<ErrorOr<Gstr1SummaryDto>> GetSummaryAsync(
        Guid shopId,
        GstReturnType returnType,
        DateOnly periodStart,
        CancellationToken cancellationToken);
}
