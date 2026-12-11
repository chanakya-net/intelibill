using System.Buffers.Text;
using System.Security.Cryptography;
using Intelibill.Licensing.Application.Reporting;
using Microsoft.AspNetCore.DataProtection;

namespace Intelibill.Licensing.Infrastructure.Reporting;

/// <summary>Reporting continuations under the service's existing Data Protection key ring, bound to query and account.</summary>
internal sealed class ReportingCursorProtector(IDataProtectionProvider protection) : IReportingCursorProtector
{
    private const string Purpose = "InteliBill.Licensing.ReportingCursor/1";

    public string Protect(string kind, Guid account, byte[] payload) =>
        Base64Url.EncodeToString(Protector(kind, account).Protect(payload));

    public byte[]? Unprotect(string kind, Guid account, string token)
    {
        if (!Base64Url.IsValid(token))
        {
            return null;
        }

        try
        {
            return Protector(kind, account).Unprotect(Base64Url.DecodeFromChars(token));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private IDataProtector Protector(string kind, Guid account) => protection.CreateProtector(Purpose, kind, account.ToString("D"));
}
