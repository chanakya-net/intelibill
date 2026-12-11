using System.Security.Cryptography;
using System.Text;

namespace Intelibill.Licensing.Application.Unit.Tests;

internal static class Fixtures
{
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>A small well-formed PDF; the handler checks the header, length and digest, not the structure.</summary>
    internal static byte[] Pdf() => Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF\n");
}
