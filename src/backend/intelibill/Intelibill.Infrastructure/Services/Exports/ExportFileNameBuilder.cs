using System.Text.RegularExpressions;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class ExportFileNameBuilder : IExportFileNameBuilder
{
    public string BuildFileName(
        string shopName,
        string format,
        string? level,
        DateOnly startDate,
        DateOnly endDate)
    {
        var sanitizedShop = SanitizeShopName(shopName);
        var extension = GetExtension(format);
        var level_or_tally = GetLevelOrTally(format, level);

        return $"{sanitizedShop}-sales-{level_or_tally}-{startDate:yyyy-MM-dd}-to-{endDate:yyyy-MM-dd}{extension}";
    }

    public string BuildGstr1FileName(GstReturnType returnType, string gstin, string fp, string format)
    {
        var prefix = returnType == GstReturnType.Iff ? "IFF" : "GSTR1";
        var extension = GetExtension(format);
        return $"{prefix}_{gstin}_{fp}{extension}";
    }

    public string GetContentType(string format)
    {
        return format.ToLowerInvariant() switch
        {
            "json" => "application/json",
            "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "pdf" => "application/pdf",
            "tallyxml" => "application/zip",
            _ => "application/octet-stream"
        };
    }

    private static string SanitizeShopName(string shopName)
    {
        // Lowercase
        var lower = shopName.ToLowerInvariant();

        // Replace whitespace with hyphens
        var with_hyphens = Regex.Replace(lower, @"\s+", "-");

        // Remove unsafe characters (keep only alphanumeric and hyphens)
        var safe = Regex.Replace(with_hyphens, @"[^a-z0-9\-]", string.Empty);

        // Collapse repeated hyphens
        var collapsed = Regex.Replace(safe, "-{2,}", "-");

        // Trim hyphens from start/end
        var trimmed = collapsed.Trim('-');

        // Fallback to "shop" if empty
        return string.IsNullOrEmpty(trimmed) ? "shop" : trimmed;
    }

    private static string GetExtension(string format)
    {
        return format.ToLowerInvariant() switch
        {
            "json" => ".json",
            "xlsx" => ".xlsx",
            "pdf" => ".pdf",
            "tallyxml" => ".zip",
            _ => ".bin"
        };
    }

    private static string GetLevelOrTally(string format, string? level)
    {
        if (string.Equals(format, "tallyXml", StringComparison.OrdinalIgnoreCase))
        {
            return "tally";
        }

        return level?.ToLowerInvariant() ?? "summary";
    }
}
