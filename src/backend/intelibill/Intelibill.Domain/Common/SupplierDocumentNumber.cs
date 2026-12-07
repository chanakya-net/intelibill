using System.Text.RegularExpressions;

namespace Intelibill.Domain.Common;

/// <summary>Comparison key shared by recorded supplier documents and GSTR-2B reconciliation.</summary>
public static partial class SupplierDocumentNumber
{
    public const int MaxLength = 40;

    public static string Normalize(string? value)
    {
        var compact = Separators().Replace(value ?? string.Empty, string.Empty);
        return LeadingZeros().Replace(compact, string.Empty).ToUpperInvariant();
    }

    [GeneratedRegex(@"[\s/\\.\-_]+", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Separators();

    // Keep one zero in an all-zero run so INV-000 and INV remain distinct.
    [GeneratedRegex(@"(?<![0-9])0+(?=[0-9])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex LeadingZeros();
}
