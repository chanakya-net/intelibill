using System.Text.RegularExpressions;

namespace Intelibill.Domain.Common;

public static partial class Uin
{
    [GeneratedRegex(@"\A[0-9]{2}[A-Z0-9]{13}\z", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Shape();

    // The GSTIN checksum and PAN layout are not established for UINs.
    public static bool IsValid(string? value) =>
        Gstin.Normalize(value) is { Length: Gstin.Length } uin && Shape().IsMatch(uin) && GstStateCodes.IsKnown(uin[..2]);
}
