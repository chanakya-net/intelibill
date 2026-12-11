namespace Intelibill.Application.Common.Normalization;

public static class CreditNoteCodeNormalizer
{
#pragma warning disable CA1062 // An explicit null guard on code would change exception behavior.
    public static string Normalize(string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
        {
            return trimmed;
        }

        var compact = new string(trimmed
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray());

        return compact;
    }
#pragma warning restore CA1062
}
