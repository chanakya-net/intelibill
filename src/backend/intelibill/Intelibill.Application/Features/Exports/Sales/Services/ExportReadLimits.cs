namespace Intelibill.Application.Features.Exports.Sales.Services;

public static class ExportReadLimits
{
    public const int PageSize = 1_000;
    public const long PdfRows = 2_000;
    public const long FileRows = 50_000;
    public const long SourceRows = 50_000;

    /// <summary>
    /// Outward rows a statutory return (GSTR-1, IFF, the GSTR-3B outward source) may read. A return cannot be
    /// narrowed the way a download can: a QRMP quarter at about 1,000 lines a day is roughly 90,000 rows, so the
    /// general source limit would leave the shop unable to file. The rows are still read in pages.
    /// </summary>
    public const long StatutoryReturnRows = 300_000;
}
