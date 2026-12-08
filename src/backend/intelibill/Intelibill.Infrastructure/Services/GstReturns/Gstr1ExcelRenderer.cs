using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Infrastructure.Services.Exports.Streaming;

namespace Intelibill.Infrastructure.Services.GstReturns;

/// <summary>
/// Renders a <see cref="Gstr1Report"/> to a multi-sheet workbook following the GSTN GSTR-1
/// Offline Tool Excel template layout.
/// </summary>
public sealed class Gstr1ExcelRenderer : IGstr1ExcelRenderer
{
    public byte[] Render(Gstr1Report report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();

        using var workbook = new XLWorkbook();
        Gstr1ExcelB2Renderer.Render(workbook, report, cancellationToken);
        Gstr1ExcelNotesRenderer.Render(workbook, report, cancellationToken);
        Gstr1ExcelSummaryRenderer.Render(workbook, report, cancellationToken);

        using var stream = new MemoryStream();
        cancellationToken.ThrowIfCancellationRequested();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public Task WriteToStreamAsync(Gstr1Report report, Stream destination, CancellationToken cancellationToken)
    {
        Gstr1ExcelSaxWriter.Write(report, destination, cancellationToken);
        return Task.CompletedTask;
    }
}
