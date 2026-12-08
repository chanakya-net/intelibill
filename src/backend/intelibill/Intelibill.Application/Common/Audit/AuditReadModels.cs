using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Intelibill.Application.Common.Audit;

public sealed record AuditEventActorDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("userId")] string? UserId,
    [property: JsonPropertyName("role")] string? Role,
    [property: JsonPropertyName("deviceId")] string? DeviceId);

public sealed record AuditEventEntityDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("id")] string Id);

public sealed record AuditEventChangeDto(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("from")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? From = null,
    [property: JsonPropertyName("to")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? To = null,
    [property: JsonPropertyName("changed")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Changed = null);

public sealed record AuditEventDto(
    [property: JsonPropertyName("v")] int V,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("shopId")] string ShopId,
    [property: JsonPropertyName("occurredAt")] string OccurredAt,
    [property: JsonPropertyName("actor")] AuditEventActorDto Actor,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("entity")] AuditEventEntityDto Entity,
    [property: JsonPropertyName("traceId")] string? TraceId,
    [property: JsonPropertyName("changes")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<AuditEventChangeDto>? Changes = null,
    [property: JsonPropertyName("summary")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string>? Summary = null,
    [property: JsonPropertyName("context")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string>? Context = null,
    [property: JsonPropertyName("truncated")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Truncated = null);

public sealed record ListAuditEventsResponse(
    IReadOnlyList<AuditEventDto> Items,
    string? NextCursor,
    int SearchWindowDays);

public sealed record AuditEventFilter(
    DateTimeOffset From,
    DateTimeOffset To,
    string? Action = null,
    string? EntityType = null,
    string? EntityId = null,
    Guid? ActorUserId = null);

public sealed record ParsedAuditEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    AuditEventDto Dto,
    string RawPayload);

public static class AuditEventParser
{
    public static bool TryParse(string payloadJson, out ParsedAuditEvent? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!TryReadRequiredCore(
                root,
                out var version,
                out var eventId,
                out var shopIdText,
                out var occurredAt,
                out var occurredAtText,
                out var action,
                out var category))
            {
                return false;
            }

            var actor = ReadActor(root);
            var entity = ReadEntity(root);
            var traceId = TryGetString(root, "traceId");
            var changes = ReadChanges(root);
            var summary = ReadStringMap(root, "summary");
            var context = ReadStringMap(root, "context");
            bool? truncated = root.TryGetProperty("truncated", out var truncProp) && truncProp.ValueKind == JsonValueKind.True
                ? true
                : null;

            var dto = new AuditEventDto(
                version,
                eventId.ToString("D"),
                shopIdText,
                occurredAtText,
                actor,
                action,
                category,
                entity,
                traceId,
                changes,
                summary,
                context,
                truncated);

            parsed = new ParsedAuditEvent(eventId, occurredAt, dto, payloadJson);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool Matches(ParsedAuditEvent item, AuditEventFilter filter)
    {
        if (item.OccurredAt < filter.From || item.OccurredAt > filter.To)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(filter.Action)
            && !string.Equals(item.Dto.Action, filter.Action, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(filter.EntityType)
            && !string.Equals(item.Dto.Entity.Type, filter.EntityType, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(filter.EntityId)
            && !string.Equals(item.Dto.Entity.Id, filter.EntityId, StringComparison.Ordinal))
        {
            return false;
        }

        if (filter.ActorUserId.HasValue)
        {
            if (string.IsNullOrWhiteSpace(item.Dto.Actor.UserId)
                || !Guid.TryParse(item.Dto.Actor.UserId, out var actorId)
                || actorId != filter.ActorUserId.Value)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadRequiredCore(
        JsonElement root,
        out int version,
        out Guid eventId,
        out string shopIdText,
        out DateTimeOffset occurredAt,
        out string occurredAtText,
        out string action,
        out string category)
    {
        version = 1;
        eventId = Guid.Empty;
        shopIdText = string.Empty;
        occurredAt = default;
        occurredAtText = string.Empty;
        action = string.Empty;
        category = string.Empty;

        if (root.TryGetProperty("v", out var versionProp) && versionProp.ValueKind == JsonValueKind.Number)
        {
            version = versionProp.GetInt32();
        }

        var rawId = TryGetString(root, "id");
        if (string.IsNullOrWhiteSpace(rawId) || !Guid.TryParse(rawId, out eventId))
        {
            return false;
        }

        var rawShopId = TryGetString(root, "shopId");
        var rawOccurredAt = TryGetString(root, "occurredAt");
        var rawAction = TryGetString(root, "action");
        var rawCategory = TryGetString(root, "category");

        if (string.IsNullOrWhiteSpace(rawShopId)
            || string.IsNullOrWhiteSpace(rawOccurredAt)
            || string.IsNullOrWhiteSpace(rawAction)
            || string.IsNullOrWhiteSpace(rawCategory))
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
            rawOccurredAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out occurredAt))
        {
            return false;
        }

        occurredAt = occurredAt.ToUniversalTime();
        shopIdText = rawShopId;
        occurredAtText = rawOccurredAt;
        action = rawAction;
        category = rawCategory;
        return true;
    }

    private static AuditEventActorDto ReadActor(JsonElement root)
    {
        if (!root.TryGetProperty("actor", out var actor) || actor.ValueKind != JsonValueKind.Object)
        {
            return new AuditEventActorDto(nameof(AuditActorKind.System), null, null, null);
        }

        return new AuditEventActorDto(
            TryGetString(actor, "kind") ?? nameof(AuditActorKind.System),
            TryGetString(actor, "userId"),
            TryGetString(actor, "role"),
            TryGetString(actor, "deviceId"));
    }

    private static AuditEventEntityDto ReadEntity(JsonElement root)
    {
        if (!root.TryGetProperty("entity", out var entity) || entity.ValueKind != JsonValueKind.Object)
        {
            return new AuditEventEntityDto("Unknown", string.Empty);
        }

        return new AuditEventEntityDto(
            TryGetString(entity, "type") ?? "Unknown",
            TryGetString(entity, "id") ?? string.Empty);
    }

    private static List<AuditEventChangeDto>? ReadChanges(JsonElement root)
    {
        if (!root.TryGetProperty("changes", out var changesProp) || changesProp.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<AuditEventChangeDto>();
        foreach (var item in changesProp.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var field = TryGetString(item, "field");
            if (string.IsNullOrWhiteSpace(field))
            {
                continue;
            }

            bool? changed = item.TryGetProperty("changed", out var changedProp) && changedProp.ValueKind == JsonValueKind.True
                ? true
                : null;
            var from = TryGetString(item, "from");
            var to = TryGetString(item, "to");
            list.Add(new AuditEventChangeDto(field, from, to, changed));
        }

        return list.Count == 0 ? null : list;
    }

    private static Dictionary<string, string>? ReadStringMap(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var mapProp) || mapProp.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in mapProp.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { } text)
            {
                map[property.Name] = text;
            }
        }

        return map.Count == 0 ? null : map;
    }

    private static string? TryGetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
}
