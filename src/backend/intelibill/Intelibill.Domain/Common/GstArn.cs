using System.Text.RegularExpressions;

namespace Intelibill.Domain.Common;

/// <summary>
/// Validation and normalisation for GST portal Acknowledgement Reference Numbers (ARN)
/// and SHA-256 hex digests of canonical return figures.
/// </summary>
public static partial class GstArn
{
    public const int Length = 15;
    public const int HashLength = 64;

    // GST portal ARN: 2-letter prefix + 2-digit state code + MMYY + 6-digit sequence + check char.
    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[0-9]{4}[0-9]{6}[A-Z0-9]$", RegexOptions.CultureInvariant, 250)]
    private static partial Regex ArnShape();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant, 250)]
    private static partial Regex HashShape();

    public static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    public static bool IsValid(string? value)
    {
        var arn = Normalize(value);
        return arn is not null && arn.Length == Length && ArnShape().IsMatch(arn);
    }

    public static string? NormalizeHash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    public static bool IsValidHash(string? value)
    {
        var hash = NormalizeHash(value);
        return hash is not null && hash.Length == HashLength && HashShape().IsMatch(hash);
    }
}
