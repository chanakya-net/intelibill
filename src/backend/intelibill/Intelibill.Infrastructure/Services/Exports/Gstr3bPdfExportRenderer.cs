using Intelibill.Application.Features.GstReturns.Gstr3b;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class Gstr3bPdfExportRenderer : IGstr3bPdfRenderer
{
    static Gstr3bPdfExportRenderer()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] Render(Gstr3bExportData data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var content = new Gstr3bPdfDocument(data, ct).GeneratePdf();
        ct.ThrowIfCancellationRequested();
        return content;
    }

    public Task WriteToStreamAsync(Gstr3bExportData data, Stream destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(destination);
        ct.ThrowIfCancellationRequested();
        new Gstr3bPdfDocument(data, ct).GeneratePdf(destination);
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
