using System.Text;
using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Queries.ExportGstr1;

public sealed record ExportGstr1Query(
    Guid ShopId,
    Guid ActorUserId,
    GstReturnType ReturnType,
    DateOnly PeriodStart,
    string Format);

public sealed class ExportGstr1QueryHandler(
    IShopRepository shopRepository,
    Gstr1ReportLoader loader,
    IGstr1ExcelRenderer excelRenderer,
    IExportFileNameBuilder fileNameBuilder)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr1ExportResult>> HandleAsync(
        ExportGstr1Query query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return AppErrors.GstReturn.OwnerOrManagerRequired;
        }

        var normalizedFormat = query.Format?.Trim().ToLowerInvariant();
        if (normalizedFormat is not ("json" or "xlsx"))
        {
            return AppErrors.Export.UnsupportedFormat;
        }

        var loaded = await loader.LoadAsync(
            query.ShopId,
            query.ReturnType,
            query.PeriodStart,
            normalizedFormat,
            cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var value = loaded.Value;
        var bytes = normalizedFormat == "json"
            ? Encoding.UTF8.GetBytes(value.CanonicalJson)
            : excelRenderer.Render(value.Report, cancellationToken);

        var fileName = fileNameBuilder.BuildGstr1FileName(
            value.Report.ReturnType,
            value.Report.Gstin,
            value.Report.Fp,
            normalizedFormat);
        var contentType = fileNameBuilder.GetContentType(normalizedFormat);

        return new Gstr1ExportResult(bytes, contentType, fileName, value.FiguresHash);
    }
#pragma warning restore CA1062
}
