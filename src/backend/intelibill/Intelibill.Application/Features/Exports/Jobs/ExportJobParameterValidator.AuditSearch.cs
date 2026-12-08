using System.Globalization;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Exports.Jobs;

public static partial class ExportJobParameterValidator
{
    public const int MaxAuditSearchRangeDays = 366;
    private const int MaxAuditFilterLength = 256;

    private static Error? ValidateAuditSearch(JsonElement root)
    {
        if (!TryGetRequiredAuditBoundary(root, "from", isEndOfDay: false, out var from)
            || !TryGetRequiredAuditBoundary(root, "to", isEndOfDay: true, out var to))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (from > to)
        {
            return Errors.Audit.InvalidDateRange;
        }

        if ((to - from) > TimeSpan.FromDays(MaxAuditSearchRangeDays))
        {
            return Errors.Audit.SearchRangeTooLarge;
        }

        if (!TryValidateOptionalAuditText(root, "action")
            || !TryValidateOptionalAuditText(root, "entityType")
            || !TryValidateOptionalAuditText(root, "entityId"))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetOptionalString(root, "actorUserId", out var actorUserId))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (actorUserId is not null && (!Guid.TryParse(actorUserId, out var parsedActor) || parsedActor == Guid.Empty))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (!TryGetOptionalString(root, "format", out var format))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (format is not null && !IsSupportedAuditSearchFormat(format))
        {
            return Errors.Export.UnsupportedFormat;
        }

        return null;
    }

    public static bool TryParseAuditBoundary(string text, bool isEndOfDay, out DateTimeOffset result)
    {
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            result = isEndOfDay
                ? new DateTimeOffset(date.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero)
                : new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            return true;
        }

        if (DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
            out var parsed))
        {
            result = parsed.ToUniversalTime();
            return true;
        }

        result = default;
        return false;
    }

    private static bool TryGetRequiredAuditBoundary(
        JsonElement root,
        string name,
        bool isEndOfDay,
        out DateTimeOffset value)
    {
        value = default;
        return TryGetRequiredString(root, name, out var text)
            && TryParseAuditBoundary(text, isEndOfDay, out value);
    }

    private static bool TryValidateOptionalAuditText(JsonElement root, string name) =>
        TryGetOptionalString(root, name, out var value)
        && (value is null || value.Length <= MaxAuditFilterLength);

    private static bool IsSupportedAuditSearchFormat(string format) =>
        string.Equals(format, "zip", StringComparison.OrdinalIgnoreCase)
        || string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
        || string.Equals(format, "ndjson", StringComparison.OrdinalIgnoreCase);
}
