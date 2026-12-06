using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Wolverine.Attributes;

namespace Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;

[WolverineHandler]
public sealed class ExportSalesQueryHandler
{
    private static readonly string[] SupportedFormats =
    [
        SalesExportFormat.Pdf,
        SalesExportFormat.Xlsx,
        SalesExportFormat.TallyXml
    ];

    private static readonly string[] SupportedLevels =
    [
        SalesExportLevel.Summary,
        SalesExportLevel.LineItems
    ];

    private readonly IExportReadStore _readStore;
    private readonly IUserRepository _userRepository;
    private readonly IShopRepository _shopRepository;
    private readonly ISalesExportDatasetBuilder _datasetBuilder;
    private readonly ISalesExcelExportRenderer _excelRenderer;
    private readonly ISalesPdfExportRenderer _pdfRenderer;
    private readonly ISalesTallyXmlExportRenderer _tallyRenderer;
    private readonly IExportFileNameBuilder _fileNameBuilder;
    private readonly IBusinessClock _businessClock;
    private readonly IShopTallySettingsRepository _tallySettingsRepository;

    public ExportSalesQueryHandler(
        IUserRepository userRepository,
        IShopRepository shopRepository,
        ISalesExportDatasetBuilder datasetBuilder,
        ISalesExcelExportRenderer excelRenderer,
        ISalesPdfExportRenderer pdfRenderer,
        ISalesTallyXmlExportRenderer tallyRenderer,
        IExportFileNameBuilder fileNameBuilder,
        IBusinessClock businessClock,
        IExportReadStore readStore,
        IShopTallySettingsRepository tallySettingsRepository)
    {
        _userRepository = userRepository;
        _shopRepository = shopRepository;
        _datasetBuilder = datasetBuilder;
        _excelRenderer = excelRenderer;
        _pdfRenderer = pdfRenderer;
        _tallyRenderer = tallyRenderer;
        _fileNameBuilder = fileNameBuilder;
        _businessClock = businessClock;
        _readStore = readStore;
        _tallySettingsRepository = tallySettingsRepository;
    }

    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<SalesExportResult>> Handle(
        ExportSalesQuery query,
        CancellationToken cancellationToken)
    {
        var authResult = await AuthorizeAsync(query, cancellationToken);
        if (authResult.IsError)
        {
            return authResult.Errors;
        }

        var (user, shop) = authResult.Value;

        var rangeResult = ResolveRange(query, shop);
        if (rangeResult.IsError)
        {
            return rangeResult.Errors;
        }

        var (startDate, endDate, datasetLevel) = rangeResult.Value;

        var datasetResult = await ReadDatasetAsync(
            shop,
            user,
            startDate,
            endDate,
            datasetLevel,
            query.Format,
            cancellationToken);
        if (datasetResult.IsError)
        {
            return datasetResult.Errors;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var rendererResult = await RenderAsync(
            shop.Id,
            query.Format,
            datasetResult.Value,
            cancellationToken);
        if (rendererResult.IsError)
        {
            return rendererResult;
        }

        var fileName = _fileNameBuilder.BuildFileName(
            shop.Name,
            query.Format,
            query.Level,
            startDate,
            endDate);

        var contentType = _fileNameBuilder.GetContentType(query.Format);
        var renderedContent = rendererResult.Value;
        return new SalesExportResult(renderedContent.Content, contentType, fileName);
    }

    private async Task<ErrorOr<(User User, Shop Shop)>> AuthorizeAsync(
        ExportSalesQuery query,
        CancellationToken cancellationToken)
    {
        var user = await _userRepository.GetByIdAsync(query.UserId, cancellationToken);
        if (user is null)
        {
            return Errors.General.NotFound(nameof(user), query.UserId);
        }

        var shop = await _shopRepository.GetByIdAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var membership = await _shopRepository.GetMembershipAsync(
            query.UserId,
            query.ShopId,
            cancellationToken);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (membership.Role == ShopRole.Staff)
        {
            return Errors.Export.UserIsNotOwnerOrManager;
        }

        return (user, shop);
    }

    private ErrorOr<(DateOnly StartDate, DateOnly EndDate, string DatasetLevel)> ResolveRange(
        ExportSalesQuery query,
        Shop shop)
    {
        var datasetLevel = string.Equals(query.Format, SalesExportFormat.TallyXml, StringComparison.OrdinalIgnoreCase)
            ? SalesExportLevel.LineItems
            : query.Level;

        var endDate = query.EndDate ?? _businessClock.Today(shop.BusinessTimeZoneId);
        var startDate = query.StartDate ?? endDate.AddDays(-29);
        if (SalesExportRange.Validate(startDate, endDate) is { } rangeFailure)
        {
            return Errors.Export.InvalidDateRange(rangeFailure);
        }

        if (!SupportedFormats.Contains(query.Format, StringComparer.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!SupportedLevels.Contains(datasetLevel, StringComparer.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedLevel;
        }

        return (startDate, endDate, datasetLevel);
    }

    private async Task<ErrorOr<SalesExportDatasetDto>> ReadDatasetAsync(
        Shop shop,
        User user,
        DateOnly startDate,
        DateOnly endDate,
        string datasetLevel,
        string format,
        CancellationToken cancellationToken)
    {
        await using var snapshot = await _readStore.OpenSnapshotAsync(cancellationToken);
        var counts = await snapshot.CountAsync(
            shop.Id,
            new(startDate, endDate),
            datasetLevel,
            format,
            cancellationToken);

        var isPdf = string.Equals(format, SalesExportFormat.Pdf, StringComparison.OrdinalIgnoreCase);
        var limit = isPdf ? ExportReadLimits.PdfRows : ExportReadLimits.FileRows;
        if (counts.OutputRows > limit)
        {
            return isPdf
                ? Errors.Export.PdfRowLimitExceeded((int)limit, counts.OutputRows, datasetLevel, format)
                : Errors.Export.RowLimitExceeded(limit, counts.OutputRows, datasetLevel, format);
        }

        if (counts.SourceRows > ExportReadLimits.SourceRows)
        {
            return Errors.Export.ReadLimitExceeded(
                ExportReadLimits.SourceRows,
                counts.SourceRows,
                datasetLevel,
                format);
        }

        return await _datasetBuilder.BuildAsync(
            snapshot,
            shop,
            user,
            startDate,
            endDate,
            datasetLevel,
            cancellationToken);
    }

    private async Task<ErrorOr<SalesExportResult>> RenderAsync(
        Guid shopId,
        string format,
        SalesExportDatasetDto dataset,
        CancellationToken cancellationToken)
    {
        if (string.Equals(format, SalesExportFormat.Xlsx, StringComparison.OrdinalIgnoreCase))
        {
            return await _excelRenderer.RenderAsync(dataset, cancellationToken);
        }

        if (string.Equals(format, SalesExportFormat.Pdf, StringComparison.OrdinalIgnoreCase))
        {
            return await _pdfRenderer.RenderAsync(dataset, cancellationToken);
        }

        if (string.Equals(format, SalesExportFormat.TallyXml, StringComparison.OrdinalIgnoreCase))
        {
            var settings = await _tallySettingsRepository.GetAsync(shopId, cancellationToken);
            var options = new TallyExportOptions(settings?.CompanyName);
            return await _tallyRenderer.RenderAsync(dataset, options, cancellationToken);
        }

        return Errors.Export.UnsupportedFormat;
    }
}
