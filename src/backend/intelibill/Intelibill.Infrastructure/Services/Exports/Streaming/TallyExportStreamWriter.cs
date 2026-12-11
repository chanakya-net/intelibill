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
        var version = SalesExportMetadataDto.CurrentAccountingExportVersion;
        WriteScopedPayload(request, (ledgers.CompanyName, version), masters, vouchers, destination, ct);
        return BuildMetadata(request, masters, vouchers);
    }

    private static void WriteScopedPayload(
        TallyRenderRequest request,
        (string CompanyName, string Version) company,
        List<TallyXmlRecord> masters,
        List<TallyXmlRecord> vouchers,
        Stream destination,
        CancellationToken ct)
    {
        var (companyName, version) = company;
        if (request.Scope == TallyExportScope.All)
        {
            TallyExportPackage.WriteToStream(
                destination,
                entryStream => TallyEnvelopeWriter.WritePayloadEnvelope(
                    entryStream,
                    TallyEnvelopeWriter.AllMastersReportName,
                    companyName,
                    version,
                    masters.Select(row => row.Element),
                    cancellationToken: ct),
                entryStream => TallyEnvelopeWriter.WritePayloadEnvelope(
                    entryStream,
                    TallyEnvelopeWriter.VouchersReportName,
                    companyName,
                    version,
                    vouchers.Select(row => row.Element),
                    cancellationToken: ct),
                request.Now,
                ct);
            return;
        }

        var reportName = request.Scope == TallyExportScope.Masters
            ? TallyEnvelopeWriter.AllMastersReportName
            : TallyEnvelopeWriter.VouchersReportName;
        var payloads = request.Scope == TallyExportScope.Masters
            ? masters.Select(row => row.Element)
            : vouchers.Select(row => row.Element);
        TallyEnvelopeWriter.WritePayloadEnvelope(
            destination,
            reportName,
            companyName,
            version,
            payloads,
            cancellationToken: ct);
    }

    private static TallyStreamFileMetadata BuildMetadata(
        TallyRenderRequest request,
        List<TallyXmlRecord> masters,
        List<TallyXmlRecord> vouchers)
    {
        var stamp = FormattableString.Invariant($"{request.From:yyyy-MM-dd}-to-{request.To:yyyy-MM-dd}");
        var archive = request.Scope == TallyExportScope.All;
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
