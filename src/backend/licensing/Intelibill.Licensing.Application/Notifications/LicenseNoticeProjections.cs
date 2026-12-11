using System.Text.Json;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Projects persisted notice rows into the merchant shop, merchant account and provider preview answers. A live
/// restriction or commercial source overrides what was recorded when the notice was planned.
/// </summary>
internal static class LicenseNoticeProjections
{
    internal static ShopLicenseNoticesV1 EmptyShopNotices(Guid shopId, DateTimeOffset now) =>
        new(LicenseNoticesV1.SchemaVersion, shopId, now, [], null, null);

    internal static ShopLicenseNoticeItemV1 ProjectShopNotice(
        NotificationJobReadRow row,
        NoticeRestrictionScope liveRestriction)
    {
        using var args = JsonDocument.Parse(row.TemplateArguments);
        var root = args.RootElement;
        var baseState = ReadString(root, "accessState", "Active");
        var baseGuidance = ReadString(root, "guidanceCode", LicenseNoticesV1.GuidanceTrialEnding);
        var (state, guidance, _) = NotificationSchedulePolicy.ProjectLiveRestriction(
            row.Threshold,
            baseState,
            baseGuidance,
            liveRestriction);
        return new ShopLicenseNoticeItemV1(
            row.Id,
            row.ScopeId,
            row.Purpose,
            row.Threshold,
            state,
            guidance,
            NotificationSchedulePolicy.CurrentTemplateKey(row.TemplateKey, guidance),
            row.DueAt,
            row.EffectiveDeadlineAt,
            row.TimeZone,
            row.Locale,
            LicenseNoticesV1.BoundShopName(ReadString(root, "shopName", string.Empty)));
    }

    internal static AccountLicenseNoticeItemV1 ProjectAccountNotice(
        NotificationJobReadRow row,
        CurrentCommercialSource? liveSource)
    {
        using var args = JsonDocument.Parse(row.TemplateArguments);
        var root = args.RootElement;
        var baseState = ReadString(root, "accessState", "Active");
        var baseGuidance = ReadString(root, "guidanceCode", LicenseNoticesV1.GuidancePaidRenewalDue);
        var (state, guidance, noLift) = liveSource is not null
            ? NotificationSchedulePolicy.ProjectLiveRestriction(row.Threshold, baseState, baseGuidance, liveSource.Restriction)
            : (baseState, baseGuidance, ReadBool(root, "paymentDoesNotLiftSuspension"));
        var coveredCount = liveSource?.CoveredShopCount ?? ReadInt(root, "coveredShopCount");
        var suspendedCount = liveSource?.SuspendedShopCount ?? ReadInt(root, "suspendedShopCount");
        var coveredNames = liveSource?.CoveredShopNames
            ?? LicenseNoticesV1.BoundShopNameSample(ReadStringArray(root, "coveredShopNames"));
        var truncated = liveSource?.CoveredShopNamesTruncated ?? (coveredCount > coveredNames.Length);
        return new AccountLicenseNoticeItemV1(
            row.Id,
            row.AccountId,
            row.Purpose,
            row.SourceKind,
            row.SourceId,
            row.Threshold,
            state,
            guidance,
            NotificationSchedulePolicy.CurrentTemplateKey(row.TemplateKey, guidance),
            row.DueAt,
            row.EffectiveDeadlineAt,
            row.TimeZone,
            row.Locale,
            row.AllowedChannels,
            coveredCount,
            coveredNames,
            ReadNullableLong(root, "evidencedTermPricePaise"),
            ReadNullableString(root, "evidencedTermCurrency"),
            ReadBool(root, "renewalQuoteRequired"),
            noLift,
            suspendedCount,
            truncated);
    }

    internal static ProviderNotificationItemV1 ProjectProviderItem(
        NotificationJobReadRow row,
        DateTimeOffset now,
        bool commercialAllowed)
    {
        using var args = JsonDocument.Parse(row.TemplateArguments);
        var root = args.RootElement;
        var isCommercialAudience = row.ScopeKind == LicenseNoticesV1.ScopeAccount;
        var coveredShopCount = isCommercialAudience ? ReadInt(root, "coveredShopCount") : 1;
        var suspendedShopCount = isCommercialAudience ? ReadInt(root, "suspendedShopCount") : 0;
        ProviderNotificationCommercialV1? commercial = null;
        if (commercialAllowed && isCommercialAudience)
        {
            var shopSample = LicenseNoticesV1.BoundShopNameSample(ReadStringArray(root, "coveredShopNames"));
            commercial = new ProviderNotificationCommercialV1(
                ReadNullableLong(root, "evidencedTermPricePaise"),
                ReadNullableString(root, "evidencedTermCurrency"),
                ReadBool(root, "renewalQuoteRequired"),
                row.DestinationHint,
                row.Audience == LicenseNoticesV1.AudienceCommercialContact
                    ? "Approved billing contact"
                    : "Verified billing role",
                shopSample,
                coveredShopCount > shopSample.Length);
        }

        return new ProviderNotificationItemV1(
            row.Id,
            row.ScopeKind,
            row.ScopeId,
            row.Audience,
            row.Purpose,
            row.SourceKind,
            row.SourceId,
            row.SourceRevision,
            row.Threshold,
            row.Status,
            row.DueAt <= now,
            row.DueAt,
            row.EffectiveDeadlineAt,
            row.TimeZone,
            row.Locale,
            row.AllowedChannels,
            row.TemplateKey,
            ReadString(root, "guidanceCode", LicenseNoticesV1.GuidanceTrialEnding),
            coveredShopCount,
            ReadBool(root, "paymentDoesNotLiftSuspension"),
            row.PlannedAt,
            commercial,
            suspendedShopCount,
            commercialAllowed ? row.EmailDelivery : null);
    }

    private static string ReadString(JsonElement root, string name, string fallback) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? fallback
            : fallback;

    private static string? ReadNullableString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static int ReadInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var value)
            ? value
            : 0;

    private static long? ReadNullableLong(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var value)
            ? value
            : null;

    private static bool ReadBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            && prop.GetBoolean();

    private static string[] ReadStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var values = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
            {
                values.Add(text);
            }
        }

        return [.. values];
    }
}
