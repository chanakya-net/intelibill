using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Intelibill.Application.Common.Audit;

public enum AuditCursorPhase
{
    Outbox,
    Table,
}

/// <summary>
/// Opaque base64url JSON pagination cursor for two-phase audit queries.
/// Never carries a partition key (shop ID) or an Azure Table continuation token.
/// </summary>
public sealed record AuditCursor(
    AuditCursorPhase Phase,
    long? OutboxBeforeId,
    DateOnly? Day,
    string? AfterRowKey)
{
    private const int MaxEncodedLength = 512;
    private const string OutboxPhaseValue = "outbox";
    private const string TablePhaseValue = "table";

    public static AuditCursor ForOutbox(long outboxBeforeId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outboxBeforeId);
        return new AuditCursor(AuditCursorPhase.Outbox, outboxBeforeId, null, null);
    }

    public static AuditCursor ForTable(DateOnly utcDay, string? afterRowKey = null) =>
        new(
            AuditCursorPhase.Table,
            null,
            utcDay,
            string.IsNullOrWhiteSpace(afterRowKey) ? null : afterRowKey.Trim());

    public string Encode()
    {
        var payload = new CursorPayload
        {
            Phase = Phase == AuditCursorPhase.Outbox ? OutboxPhaseValue : TablePhaseValue,
            OutboxBeforeId = OutboxBeforeId,
            Day = Day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            AfterRowKey = AfterRowKey,
        };

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        return Convert.ToBase64String(jsonBytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryParse(string? encoded, out AuditCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        var trimmed = encoded.Trim();
        if (trimmed.Length > MaxEncodedLength)
        {
            return false;
        }

        if (!TryDecodeBase64Url(trimmed, out var jsonBytes))
        {
            return false;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<CursorPayload>(jsonBytes);
            if (payload is null)
            {
                return false;
            }

            return TryBuildCursor(payload, out cursor);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryBuildCursor(CursorPayload payload, out AuditCursor? cursor)
    {
        cursor = null;

        if (string.Equals(payload.Phase, OutboxPhaseValue, StringComparison.Ordinal))
        {
            if (!payload.OutboxBeforeId.HasValue
                || payload.OutboxBeforeId.Value <= 0
                || payload.Day is not null
                || payload.AfterRowKey is not null)
            {
                return false;
            }

            cursor = ForOutbox(payload.OutboxBeforeId.Value);
            return true;
        }

        if (string.Equals(payload.Phase, TablePhaseValue, StringComparison.Ordinal))
        {
            if (payload.OutboxBeforeId.HasValue
                || string.IsNullOrWhiteSpace(payload.Day)
                || !DateOnly.TryParseExact(
                    payload.Day,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var day))
            {
                return false;
            }

            if (payload.AfterRowKey is not null && payload.AfterRowKey.Length > 128)
            {
                return false;
            }

            cursor = ForTable(day, payload.AfterRowKey);
            return true;
        }

        return false;
    }

    private static bool TryDecodeBase64Url(string input, out byte[] bytes)
    {
        bytes = [];
        var padded = input.Replace('-', '+').Replace('_', '/');
        var remainder = padded.Length % 4;
        if (remainder == 1)
        {
            return false;
        }

        if (remainder > 0)
        {
            padded = padded.PadRight(padded.Length + (4 - remainder), '=');
        }

        try
        {
            bytes = Convert.FromBase64String(padded);
            return bytes.Length > 0 && Encoding.UTF8.GetCharCount(bytes) > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed class CursorPayload
    {
        [JsonPropertyName("phase")]
        public string? Phase { get; set; }

        [JsonPropertyName("outboxBeforeId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? OutboxBeforeId { get; set; }

        [JsonPropertyName("day")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Day { get; set; }

        [JsonPropertyName("afterRowKey")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AfterRowKey { get; set; }
    }
}
