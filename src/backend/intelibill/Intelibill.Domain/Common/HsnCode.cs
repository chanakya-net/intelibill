namespace Intelibill.Domain.Common;

/// <summary>Validation and normalisation for GST HSN (goods) and SAC (services) codes.</summary>
public static class HsnCode
{
    public static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool IsWellFormed(string? value) =>
        Normalize(value) is { Length: 4 or 6 or 8 } normalized
        && normalized.All(char.IsAsciiDigit);

    public static bool HasAtLeastDigits(string? value, int minimumDigits) =>
        Normalize(value) is { Length: 4 or 6 or 8 } normalized
        && normalized.Length >= minimumDigits
        && normalized.All(char.IsAsciiDigit);

    public static bool IsDigitsBetween(string? value, int minLength, int maxLength) =>
        Normalize(value) is { } normalized
        && normalized.Length >= minLength
        && normalized.Length <= maxLength
        && normalized.All(char.IsDigit);
}
