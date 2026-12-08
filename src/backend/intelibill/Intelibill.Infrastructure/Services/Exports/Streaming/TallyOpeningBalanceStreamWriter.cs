using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed record TallyOpeningBalanceStreamResult(
    string ContentType,
    string FileName,
    int MasterCount);

internal static class TallyOpeningBalanceStreamWriter
{
    public static ErrorOr<TallyOpeningBalanceStreamResult> WriteToStream(
        TallyOpeningBalances source,
        TallyLedgerResolver ledger,
        Stream destination,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        var document = TallyOpeningBalanceXmlWriter.ToXml(source, ledger);
        if (ledger.Errors.Count > 0)
        {
            return ledger.Errors.ToList();
        }

        var count = document.Descendants("TALLYMESSAGE").Count();
        var rows = count + document.Descendants()
            .LongCount(element => element.Name.LocalName is "BILLALLOCATIONS.LIST" or "BATCHALLOCATIONS.LIST");
        if (rows > ExportReadLimits.FileRows)
        {
            return Errors.Export.RowLimitExceeded(ExportReadLimits.FileRows, rows, "tally", "xml");
        }

        cancellationToken.ThrowIfCancellationRequested();
        TallyEnvelopeWriter.WriteToStream(destination, document);
        return new TallyOpeningBalanceStreamResult(
            "application/xml",
            FormattableString.Invariant($"tally-opening-balances-{source.AsOf:yyyy-MM-dd}.xml"),
            count);
    }
}
