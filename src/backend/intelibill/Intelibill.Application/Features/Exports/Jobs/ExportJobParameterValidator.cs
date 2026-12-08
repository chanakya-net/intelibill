using System.Globalization;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.ProfitLoss.Queries.ExportProfitLoss;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Exports.Jobs;

public static partial class ExportJobParameterValidator
{
    private const int MaxParametersJsonBytes = 16 * 1024;
    private const int MaxSearchLength = 200;

    private static readonly string[] ProfitLossTypes =
        ["all", "sale", "saleReturn", "saleCancellation", "inventoryAdjustment"];

    public static Error? Validate(ExportJobKind kind, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (Encoding.UTF8.GetByteCount(parameters.GetRawText()) > MaxParametersJsonBytes)
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return kind switch
        {
            ExportJobKind.Sales => ValidateSales(parameters),
            ExportJobKind.ProfitLoss => ValidateProfitLoss(parameters),
            ExportJobKind.Tally => ValidateTally(parameters),
            ExportJobKind.TallyBatch => ValidateTallyBatch(parameters),
            ExportJobKind.TallyOpeningBalances => ValidateTallyOpeningBalances(parameters),
            ExportJobKind.Gstr1 => ValidateGstr1(parameters),
            ExportJobKind.Gstr2b => ValidateGstr2b(parameters),
            ExportJobKind.Gstr3b => ValidateGstr3b(parameters),
            ExportJobKind.AuditSearch => ValidateAuditSearch(parameters),
            _ => Errors.ExportJob.UnsupportedKind,
        };
    }

    public static string Canonicalize(JsonElement parameters)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(writer, parameters);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public static string CanonicalizeJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Canonicalize(document.RootElement);
    }

    private static Error? ValidateSales(JsonElement root)
    {
        if (!TryGetRequiredString(root, "format", out var format) || !SalesExportFormat.IsSupported(format))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!TryGetRequiredString(root, "level", out var level) || !IsSupportedSalesLevel(level))
        {
            return Errors.Export.UnsupportedLevel;
        }

        if (!TryGetOptionalDate(root, "startDate", out var start)
            || !TryGetOptionalDate(root, "endDate", out var end))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (start.HasValue && end.HasValue)
        {
            return SalesExportRange.Validate(start.Value, end.Value);
        }

        return null;
    }

    private static Error? ValidateProfitLoss(JsonElement root)
    {
        if (!TryGetOptionalString(root, "format", out var format))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (format is not null && !string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!TryGetOptionalDate(root, "from", out var from)
            || !TryGetOptionalDate(root, "to", out var to))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (from.HasValue && to.HasValue && !ProfitLossExportRange.IsValid(from.Value, to.Value))
        {
            return Errors.Export.InvalidDateRange;
        }

        if (!TryGetOptionalString(root, "type", out var type))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (type is not null && !ProfitLossTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetOptionalString(root, "search", out var search))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (search is not null && search.Length > MaxSearchLength)
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return null;
    }

    private static Error? ValidateTally(JsonElement root)
    {
        if (!TryGetRequiredDate(root, "from", out var from)
            || !TryGetRequiredDate(root, "to", out var to))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (SalesExportRange.Validate(from, to) is { } rangeError)
        {
            return rangeError;
        }

        if (!TryGetOptionalString(root, "scope", out var scope))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (scope is not null && !IsTallyScope(scope))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return null;
    }

    private static Error? ValidateTallyBatch(JsonElement root)
    {
        if (!TryGetRequiredDate(root, "from", out var from)
            || !TryGetRequiredDate(root, "to", out var to))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (SalesExportRange.Validate(from, to) is { } rangeError)
        {
            return rangeError;
        }

        if (!TryGetRequiredString(root, "scope", out var scope) || !IsTallyScope(scope))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetRequiredString(root, "mode", out var mode) || !IsTallyMode(mode))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return null;
    }

    private static Error? ValidateTallyOpeningBalances(JsonElement root) =>
        TryGetRequiredDate(root, "asOf", out _)
            ? null
            : Errors.ExportJob.InvalidParameters;

    private static Error? ValidateGstr1(JsonElement root)
    {
        if (!TryGetRequiredString(root, "returnType", out var returnType)
            || !IsGstr1ReturnType(returnType))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetRequiredString(root, "period", out var period)
            || !GstReturnMonth.TryParse(period, out _))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetOptionalString(root, "format", out var format))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (format is not null
            && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedFormat;
        }

        return null;
    }

    private static Error? ValidateGstr2b(JsonElement root)
    {
        if (!TryGetRequiredString(root, "period", out var period)
            || !GstReturnMonth.TryParse(period, out _))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetRequiredString(root, "kind", out var kind)
            || !IsGstr2bExportKind(kind))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetOptionalString(root, "format", out var format))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (format is not null && !string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedFormat;
        }

        return null;
    }

    private static Error? ValidateGstr3b(JsonElement root)
    {
        if (!TryGetRequiredString(root, "period", out var period)
            || !Gstr3bPeriod.TryParse(period, out _))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetRequiredString(root, "format", out var format)
            || (!string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase)))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!TryGetOptionalString(root, "view", out var view))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (view is not null
            && !string.Equals(view, "current", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(view, "filed", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return null;
    }

    private static bool IsSupportedSalesLevel(string level) =>
        SalesExportLevel.IsSupported(level)
        || string.Equals(level, "line-items", StringComparison.OrdinalIgnoreCase);

    private static bool IsTallyScope(string scope) =>
        string.Equals(scope, "All", StringComparison.OrdinalIgnoreCase)
        || string.Equals(scope, "Masters", StringComparison.OrdinalIgnoreCase)
        || string.Equals(scope, "Vouchers", StringComparison.OrdinalIgnoreCase);

    private static bool IsTallyMode(string mode) =>
        string.Equals(mode, "OnlyNew", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mode, "Full", StringComparison.OrdinalIgnoreCase);

    private static bool IsGstr1ReturnType(string returnType) =>
        string.Equals(returnType, "gstr1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(returnType, "iff", StringComparison.OrdinalIgnoreCase);

    private static bool IsGstr2bExportKind(string kind) =>
        string.Equals(kind, "reconciliation", StringComparison.OrdinalIgnoreCase)
        || string.Equals(kind, "ims-advice", StringComparison.OrdinalIgnoreCase);

    private static bool TryGetRequiredString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var text = element.GetString()?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        value = text;
        return true;
    }

    private static bool TryGetOptionalString(JsonElement root, string name, out string? value)
    {
        value = null;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var text = element.GetString()?.Trim();
        value = string.IsNullOrEmpty(text) ? null : text;
        return true;
    }

    private static bool TryGetRequiredDate(JsonElement root, string name, out DateOnly date)
    {
        date = default;
        if (!TryGetRequiredString(root, name, out var text))
        {
            return false;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool TryGetOptionalDate(JsonElement root, string name, out DateOnly? date)
    {
        date = null;
        if (!TryGetOptionalString(root, name, out var text))
        {
            return false;
        }

        if (text is null)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }
                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }
}
