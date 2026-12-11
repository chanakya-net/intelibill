namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// The billing contact email rule that the delegated contact writes, the standalone proof and the email options share.
/// </summary>
public static class BillingContactEmailRule
{
    public static bool IsValidEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length is < 5 or > 254 || trimmed.Any(char.IsControl) || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = trimmed.IndexOf('@');
        return at > 0
            && at == trimmed.LastIndexOf('@')
            && at < trimmed.Length - 2
            && trimmed[(at + 1)..].Contains('.', StringComparison.Ordinal);
    }
}
