using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Queries;

public interface IGstr2bWorkbookRenderer
{
    Gstr2bExportDto Render(Gstr2bReport report, Gstr2bExportKind kind, CancellationToken ct);

    Task WriteToStreamAsync(Gstr2bReport report, Gstr2bExportKind kind, Stream destination, CancellationToken ct);
}

public sealed class ExportGstr2bQueryHandler(
    Gstr2bReadService reader, IGstReturnReadStore snapshots, IGstr2bWorkbookRenderer workbooks)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr2bExportDto>> HandleAsync(ExportGstr2bQuery query, CancellationToken ct)
    {
        if (!Enum.IsDefined(query.Kind))
        {
            return Errors.Gstr2b.ExportInvalid;
        }

        var report = await ReadSnapshotAsync(query, ct);
        if (report.IsError)
        {
            return report.Errors;
        }

        if (report.Value.Summary.CurrentImport is null)
        {
            return Errors.Gstr2b.NotImported;
        }

        return workbooks.Render(report.Value, query.Kind, ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Gstr2bReport>> ReadSnapshotAsync(ExportGstr2bQuery query, CancellationToken ct)
    {
        await using var snapshot = await snapshots.OpenSnapshotAsync(ct);
        var shop = await reader.AuthorizeAsync(query.ShopId, query.Actor, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        return await reader.ReadReportAsync(shop.Value, query.Period, ct);
    }
}
