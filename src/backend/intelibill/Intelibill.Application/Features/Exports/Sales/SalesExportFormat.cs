namespace Intelibill.Application.Features.Exports.Sales;

public static class SalesExportFormat
{
    public const string Xlsx = "xlsx";
    public const string Pdf = "pdf";

    private static readonly string[] SupportedFormats = [Xlsx, Pdf];

    public static bool IsSupported(string format) =>
        SupportedFormats.Contains(format, StringComparer.OrdinalIgnoreCase);
}
