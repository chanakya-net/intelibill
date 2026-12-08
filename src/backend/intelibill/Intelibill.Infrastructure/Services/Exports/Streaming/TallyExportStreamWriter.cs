using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed record TallyStreamFileMetadata(
    string ContentType,
    string FileName,
    int MasterCount,
    int VoucherCount,
    int AlterCount,
    int CancelCount,
    Guid? BatchId);

internal sealed record TallyStreamRenderResult(
    TallyStreamFileMetadata Metadata,
    IReadOnlyCollection<TallyExportItem> Items);

internal static class TallyExportStreamWriter
{
    public static TallyStreamFileMetadata WritePayloadStream(
        TallyRenderRequest request,
        TallyLedgerResolver ledgers,
        List<TallyXmlRecord> masters,
        List<TallyXmlRecord> vouchers,
        Stream destination,
        CancellationToken ct)
    {
        var stamp = FormattableString.Invariant($"{request.From:yyyy-MM-dd}-to-{request.To:yyyy-MM-dd}");
        var version = SalesExportMetadataDto.CurrentAccountingExportVersion;
        var archive = request.Scope == TallyExportScope.All;

        if (archive)
        {
            TallyExportPackage.WriteToStream(
                destination,
                entryStream => TallyEnvelopeWriter.WritePayloadEnvelope(
                    entryStream,
                    TallyEnvelopeWriter.AllMastersReportName,
                    ledgers.CompanyName,
                    version,
                    masters.Select(row => row.Element),
                    cancellationToken: ct),
                entryStream => TallyEnvelopeWriter.WritePayloadEnvelope(
                    entryStream,
                    TallyEnvelopeWriter.VouchersReportName,
                    ledgers.CompanyName,
                    version,
                    vouchers.Select(row => row.Element),
                    cancellationToken: ct),
                request.Now,
                ct);
        }
        else if (request.Scope == TallyExportScope.Masters)
        {
            TallyEnvelopeWriter.WritePayloadEnvelope(
                destination,
                TallyEnvelopeWriter.AllMastersReportName,
                ledgers.CompanyName,
                version,
                masters.Select(row => row.Element),
                cancellationToken: ct);
        }
        else
        {
            TallyEnvelopeWriter.WritePayloadEnvelope(
                destination,
                TallyEnvelopeWriter.VouchersReportName,
                ledgers.CompanyName,
                version,
                vouchers.Select(row => row.Element),
                cancellationToken: ct);
        }

        var extension = archive ? "zip" : "xml";
        var alterCount = masters.Count(row => row.Action == TallyExportAction.Alter)
            + vouchers.Count(row => row.Action == TallyExportAction.Alter);
        return new TallyStreamFileMetadata(
            archive ? "application/zip" : "application/xml",
            $"tally-{request.Scope.ToString().ToLowerInvariant()}-{stamp}.{extension}",
            masters.Count,
            vouchers.Count,
            alterCount,
            vouchers.Count(row => row.Action == TallyExportAction.Cancel),
            request.BatchId);
    }
}
