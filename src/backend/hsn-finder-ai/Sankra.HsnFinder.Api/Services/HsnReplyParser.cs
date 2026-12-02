using System.Text.Json;
using System.Text.RegularExpressions;
using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services;

public static partial class HsnReplyParser
{
    public const string EmptyReply = "empty_reply";
    public const string NotJson = "not_json";
    public const string NotAnArray = "not_an_array";

    private const string HsnNumberProperty = "hsn_number";
    private const string GstRateProperty = "gst_rate";

    public static HsnReplyParseResult Parse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return HsnReplyParseResult.Failed(EmptyReply);
        }

        try
        {
            using var document = JsonDocument.Parse(reply);

            return document.RootElement.ValueKind == JsonValueKind.Array
                ? ReadItems(document.RootElement)
                : HsnReplyParseResult.Failed(NotAnArray);
        }
        catch (JsonException)
        {
            return HsnReplyParseResult.Failed(NotJson);
        }
    }

    private static HsnReplyParseResult ReadItems(JsonElement array)
    {
        var suggestions = new List<HsnSuggestion>();
        var dropped = 0;

        foreach (var item in array.EnumerateArray())
        {
            if (!TryReadSuggestion(item, out var suggestion))
            {
                dropped++;
                continue;
            }

            if (!suggestions.Contains(suggestion))
            {
                suggestions.Add(suggestion);
            }
        }

        return new HsnReplyParseResult(suggestions, dropped, null);
    }

    private static bool TryReadSuggestion(JsonElement item, out HsnSuggestion suggestion)
    {
        suggestion = new HsnSuggestion(string.Empty, string.Empty);

        if (item.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var hsnNumber = ReadString(item, HsnNumberProperty);
        var gstRate = ReadString(item, GstRateProperty);

        if (hsnNumber is null
            || gstRate is null
            || !HsnNumberPattern().IsMatch(hsnNumber)
            || !GstRatePattern().IsMatch(gstRate))
        {
            return false;
        }

        suggestion = new HsnSuggestion(hsnNumber, gstRate);
        return true;
    }

    private static string? ReadString(JsonElement item, string propertyName)
        => item.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // [0-9] rather than \d: \d also matches digits of other scripts, which are not valid in a tariff code.
    [GeneratedRegex("^(?:[0-9]{4}|[0-9]{6}|[0-9]{8})$", RegexOptions.CultureInvariant)]
    private static partial Regex HsnNumberPattern();

    [GeneratedRegex("^[0-9]+(?:\\.[0-9]+)?%$", RegexOptions.CultureInvariant)]
    private static partial Regex GstRatePattern();
}
