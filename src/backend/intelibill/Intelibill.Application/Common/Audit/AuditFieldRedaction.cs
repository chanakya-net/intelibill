namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Field-name classification for permanent audit payloads. Mirrors <c>LogEventRedactor</c>
/// credential rules and enforces Change 6 (personal fields never carry values in WORM storage).
/// </summary>
public static class AuditFieldRedaction
{
    private static readonly HashSet<string> CredentialNames =
    [
        with(StringComparer.Ordinal),
        "authorization", "proxyauthorization", "cookie", "setcookie", "querystring",
        "code", "verificationcode", "confirmationcode", "otp", "otpcode", "pin",
        "totpcode", "recoverycode", "recoverycodes",
        "token", "accesstoken", "refreshtoken", "idtoken", "rawtoken", "bearer",
        "password", "secret", "clientsecret", "apikey", "xapikey", "privatekey",
        "signature", "connectionstring", "credential", "credentials", "link", "resetlink",
    ];

    private static readonly string[] CredentialSuffixes =
    [
        "password", "token", "secret", "apikey", "privatekey", "connectionstring",
        "cookie", "link", "otp", "credential", "credentials",
    ];

    private static readonly HashSet<string> PersonalNames =
    [
        with(StringComparer.Ordinal),
        "email", "emailaddress", "phone", "phonenumber", "mobile",
        "cardnumber", "aadhaar", "pan",
        "name", "fullname", "address", "bankaccountnumber", "accountnumber",
    ];

    private static readonly string[] PersonalSuffixes =
    [
        "email", "emailaddress", "phone", "phonenumber", "address", "accountnumber",
    ];

    public static bool IsCredentialName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var normalized = Normalize(name);
        if (normalized.Length == 0)
        {
            return false;
        }

        if (CredentialNames.Contains(normalized))
        {
            return true;
        }

        foreach (var suffix in CredentialSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsPersonalFieldName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var normalized = Normalize(name);
        if (normalized.Length == 0)
        {
            return false;
        }

        if (PersonalNames.Contains(normalized))
        {
            return true;
        }

        foreach (var suffix in PersonalSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string name)
    {
        Span<char> buffer = name.Length <= 128 ? stackalloc char[name.Length] : new char[name.Length];
        var length = 0;
        foreach (var ch in name)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                buffer[length++] = char.ToLowerInvariant(ch);
            }
        }

        return new string(buffer[..length]);
    }
}
