using System.Globalization;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class ExportJobParameterReader
{
    public static ErrorOr<JsonDocument> ParseObject(string parametersJson)
    {
        if (string.IsNullOrWhiteSpace(parametersJson))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        try
        {
            var document = JsonDocument.Parse(parametersJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                return Errors.ExportJob.InvalidParameters;
            }

            return document;
        }
        catch (JsonException)
        {
            return Errors.ExportJob.InvalidParameters;
        }
    }

    public static bool TryGetRequiredString(JsonElement root, string name, out string value)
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

    public static bool TryGetOptionalString(JsonElement root, string name, out string? value)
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

    public static bool TryGetRequiredDate(JsonElement root, string name, out DateOnly date)
    {
        date = default;
        if (!TryGetRequiredString(root, name, out var text))
        {
            return false;
        }

        return DateOnly.TryParseExact(
            text,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    public static bool TryGetOptionalDate(JsonElement root, string name, out DateOnly? date)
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

        if (!DateOnly.TryParseExact(
            text,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }
}
