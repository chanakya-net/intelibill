using System.Text.RegularExpressions;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class ExportFileNameBuilder : IExportFileNameBuilder
{
#pragma warning disable CA1062 // An explicit null guard on format and shopName would change exception behavior.
    public string BuildFileName(
        string shopName,
        string format,
        string? level,
        DateOnly startDate,
        DateOnly endDate)
    {
        var sanitizedShop = SanitizeShopName(shopName);
        var extension = GetExtension(format);
        var normalizedLevel = level?.ToLowerInvariant() ?? "summary";

        return $"{sanitizedShop}-sales-{normalizedLevel}-{startDate:yyyy-MM-dd}-to-{endDate:yyyy-MM-dd}{extension}";
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on format would change exception behavior.
    public string BuildGstr1FileName(GstReturnType returnType, string gstin, string fp, string format)
    {
        var prefix = returnType == GstReturnType.Iff ? "IFF" : "GSTR1";
        var extension = GetExtension(format);
        return $"{prefix}_{gstin}_{fp}{extension}";
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on format would change exception behavior.
    public string GetContentType(string format)
    {
        return format.ToLowerInvariant() switch
        {
            "json" => "application/json",
            "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "pdf" => "application/pdf",
            _ => "application/octet-stream"
        };
    }
#pragma warning restore CA1062

    internal static string SanitizeShopName(string shopName)
    {
        var withHyphens = Whitespace().Replace(shopName.ToLowerInvariant(), "-");
        var safe = UnsafeCharacters().Replace(withHyphens, string.Empty);
        var trimmed = RepeatedHyphens().Replace(safe, "-").Trim('-');
        return string.IsNullOrEmpty(trimmed) ? "shop" : trimmed;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[^a-z0-9\-]")]
    private static partial Regex UnsafeCharacters();

    [GeneratedRegex("-{2,}")]
    private static partial Regex RepeatedHyphens();

    private static string GetExtension(string format)
    {
        return format.ToLowerInvariant() switch
        {
            "json" => ".json",
            "xlsx" => ".xlsx",
            "pdf" => ".pdf",
            _ => ".bin"
        };
    }

}
