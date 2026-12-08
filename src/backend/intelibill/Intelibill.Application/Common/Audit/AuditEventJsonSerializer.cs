using System.Buffers;
using System.Globalization;
using System.Text.Json;

namespace Intelibill.Application.Common.Audit;

internal readonly record struct SanitizedAuditChange(
    string Field,
    string? From,
    string? To,
    bool ChangedOnly);

internal readonly record struct AuditPayloadEnvelope(
    Guid EventId,
    Guid? ShopId,
    Guid? UserId,
    DateTimeOffset OccurredAt,
    AuditActor Actor,
    string Action,
    AuditCategory Category,
    AuditEntityRef Entity,
    string? TraceId,
    List<SanitizedAuditChange>? Changes,
    List<KeyValuePair<string, string>>? Summary,
    List<KeyValuePair<string, string>>? Context,
    bool Truncated);

/// <summary>
/// Serializes sanitized audit events to compact single-line version-1 UTF-8 JSON.
/// </summary>
internal static class AuditEventJsonSerializer
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        SkipValidation = false,
    };

    public static byte[] SerializePayloadBytes(in AuditPayloadEnvelope envelope)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using var writer = new Utf8JsonWriter(buffer, WriterOptions);

        writer.WriteStartObject();
        writer.WriteNumber("v", AuditEventWriter.CurrentVersion);
        writer.WriteString("id", envelope.EventId.ToString("D"));
        if (envelope.ShopId.HasValue)
        {
            writer.WriteString("shopId", envelope.ShopId.Value.ToString("D"));
        }

        if (envelope.UserId.HasValue)
        {
            writer.WriteString("userId", envelope.UserId.Value.ToString("D"));
        }

        writer.WriteString("occurredAt", envelope.OccurredAt.ToString("O", CultureInfo.InvariantCulture));

        WriteActor(writer, envelope.Actor);

        writer.WriteString("action", envelope.Action);
        writer.WriteString("category", envelope.Category.ToString());

        writer.WriteStartObject("entity");
        writer.WriteString("type", envelope.Entity.Type);
        writer.WriteString("id", envelope.Entity.Id);
        writer.WriteEndObject();

        WriteNullableString(writer, "traceId", envelope.TraceId);
        WriteChanges(writer, envelope.Changes);
        WriteMap(writer, "summary", envelope.Summary);
        WriteMap(writer, "context", envelope.Context);

        if (envelope.Truncated)
        {
            writer.WriteBoolean("truncated", true);
        }

        writer.WriteEndObject();
        writer.Flush();

        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteActor(Utf8JsonWriter writer, AuditActor actor)
    {
        writer.WriteStartObject("actor");
        writer.WriteString("kind", actor.Kind.ToString());

        if (actor.UserId.HasValue)
        {
            writer.WriteString("userId", actor.UserId.Value.ToString("D"));
        }
        else
        {
            writer.WriteNull("userId");
        }

        WriteNullableString(writer, "role", actor.Role);
        WriteNullableString(writer, "deviceId", actor.DeviceId);
        writer.WriteEndObject();
    }

    private static void WriteChanges(Utf8JsonWriter writer, List<SanitizedAuditChange>? changes)
    {
        if (changes is null || changes.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("changes");
        foreach (var change in changes)
        {
            writer.WriteStartObject();
            writer.WriteString("field", change.Field);
            if (change.ChangedOnly)
            {
                writer.WriteBoolean("changed", true);
            }
            else
            {
                WriteNullableString(writer, "from", change.From);
                WriteNullableString(writer, "to", change.To);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteMap(
        Utf8JsonWriter writer,
        string propertyName,
        List<KeyValuePair<string, string>>? entries)
    {
        if (entries is null || entries.Count == 0)
        {
            return;
        }

        writer.WriteStartObject(propertyName);
        foreach (var (key, value) in entries)
        {
            writer.WriteString(key, value);
        }

        writer.WriteEndObject();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }
}
