using System.Globalization;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Hsn.Queries.LookupHsn;

/// <summary>
/// Turns the finder's pairs into suggestions. The finder relays an AI model's answer, so each pair is checked
/// again here and a pair that fails is left out rather than failing the lookup.
/// </summary>
internal static class ExternalHsnSuggestionReader
{
    private const NumberStyles RateStyle = NumberStyles.AllowDecimalPoint;
    private const decimal MaxGstRate = 100m;

    public static IReadOnlyList<HsnSuggestion> Read(IReadOnlyList<ExternalHsnSuggestion> pairs)
    {
        var suggestions = new List<HsnSuggestion>();

        foreach (var pair in pairs)
        {
            var suggestion = TryRead(pair);
            if (suggestion is not null && !suggestions.Contains(suggestion))
            {
                suggestions.Add(suggestion);
            }
        }

        return suggestions;
    }

    private static HsnSuggestion? TryRead(ExternalHsnSuggestion? pair)
    {
        if (pair is null || !IsHsnCode(pair.HsnNumber))
        {
            return null;
        }

        var gstRate = ParseRate(pair.GstRate);

        return gstRate is null
            ? null
            : new HsnSuggestion(pair.HsnNumber!, gstRate.Value);
    }

    private static bool IsHsnCode(string? value)
        => value is { Length: 4 or 6 or 8 } && value.All(char.IsAsciiDigit);

    private static decimal? ParseRate(string? value)
    {
        if (value is null || !value.EndsWith('%'))
        {
            return null;
        }

        var parsed = decimal.TryParse(value.AsSpan(0, value.Length - 1), RateStyle, CultureInfo.InvariantCulture, out var rate);

        return parsed && rate <= MaxGstRate
            ? rate
            : null;
    }
}
