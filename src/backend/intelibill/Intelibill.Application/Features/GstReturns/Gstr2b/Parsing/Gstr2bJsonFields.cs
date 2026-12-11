using System.Globalization;
using System.Text.Json;
using Intelibill.Domain.Common;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;

internal static class Gstr2bJsonFields
{
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public static JsonElement Field(JsonElement value, string name) =>
        value.TryGetProperty(name, out var element) ? element : default;

    public static JsonElement RequireObject(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object ? value : throw new Gstr2bJsonFieldException(name);

    public static JsonElement.ArrayEnumerator ReadArray(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : throw new Gstr2bJsonFieldException(name);

    public static string? Text(JsonElement owner, string name, string? alias = null)
    {
        var value = WithAlias(owner, name, alias);
        return value.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => null,
            JsonValueKind.String => DecodeText(value, name),
            _ => throw new Gstr2bJsonFieldException(name),
        };
    }

    private static string? DecodeText(JsonElement value, string name)
    {
        try
        {
            var text = value.GetString()!;
            // Stored document text fields cannot contain NUL characters.
            if (text.Contains('\0', StringComparison.Ordinal))
            {
                throw new Gstr2bJsonFieldException(name);
            }

            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (InvalidOperationException)
        {
            // System.Text.Json decodes potentially invalid Unicode escapes when the value is read.
            throw new Gstr2bJsonFieldException(name);
        }
    }

    public static string RequiredText(JsonElement owner, string name, string? alias = null) =>
        Text(owner, name, alias) ?? throw new Gstr2bJsonFieldException(name);

    public static string ReferenceNumber(JsonElement owner, string name)
    {
        var value = Field(owner, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : RequiredText(owner, name);
    }

    public static GstReturnMonth ParseMonth(string period)
    {
        if (period.Length == 6
            && GstReturnMonth.TryParse($"{period[2..]}-{period[..2]}", out var month)
            && month.IsValidGstPeriod)
        {
            return month;
        }

        throw new Gstr2bJsonFieldException("period");
    }

    public static DateOnly? Date(JsonElement owner, string name, string? alias = null)
    {
        var value = Text(owner, name, alias);
        if (value is null)
        {
            return null;
        }

        return DateOnly.TryParseExact(value, "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new Gstr2bJsonFieldException(name);
    }

    public static DateOnly RequiredDate(JsonElement owner, string name, string? alias = null) =>
        Date(owner, name, alias) ?? throw new Gstr2bJsonFieldException(name);

    public static string StateCode(JsonElement owner)
    {
        var value = Field(owner, "pos");
        var state = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number.ToString("00", CultureInfo.InvariantCulture)
            : RequiredText(owner, "pos");
        return GstStateCodes.IsKnown(state) ? state : throw new Gstr2bJsonFieldException("pos");
    }

    public static decimal? Money(JsonElement owner, string name, string? alias = null)
    {
        var value = WithAlias(owner, name, alias);
        if (value.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        var valid = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out var amount) ? amount : -1m,
            JsonValueKind.String => decimal.TryParse(
                DecodeText(value, name), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ? amount : -1m,
            _ => -1m,
        };

        return IsValidAmount(valid) ? valid : throw new Gstr2bJsonFieldException(name);
    }

    public static decimal RequiredMoney(JsonElement owner, string name) =>
        Money(owner, name) ?? throw new Gstr2bJsonFieldException(name);

    public static bool IsValidAmount(decimal amount) =>
        amount >= 0 && amount <= MaxAmount && decimal.Round(amount, 2) == amount;

    private static JsonElement WithAlias(JsonElement owner, string name, string? alias)
    {
        var value = Field(owner, name);
        if (alias is null)
        {
            return value;
        }

        var alternative = Field(owner, alias);
        if (alternative.ValueKind == JsonValueKind.Undefined)
        {
            return value;
        }

        if (value.ValueKind != JsonValueKind.Undefined && !JsonElement.DeepEquals(value, alternative))
        {
            throw new Gstr2bJsonFieldException(name);
        }

        return alternative;
    }
}

internal sealed class Gstr2bJsonFieldException(string position) : Exception
{
    public string Position { get; } = position;
}

internal sealed class Gstr2bDocumentLimitException : Exception;
