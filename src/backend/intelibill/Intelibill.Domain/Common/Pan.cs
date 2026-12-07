using System.Text.RegularExpressions;

namespace Intelibill.Domain.Common;

public static partial class Pan
{
    public const int Length = 10;

    [GeneratedRegex(@"\A[A-Z]{5}[0-9]{4}[A-Z]\z", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Shape();

    public static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    public static bool IsValid(string? value) => Normalize(value) is { Length: Length } pan && Shape().IsMatch(pan);

    public static bool MatchesGstin(string? pan, string gstin) =>
        Gstin.Normalize(gstin) is { Length: Gstin.Length } normalized && Normalize(pan) == normalized.Substring(2, Length);
}
