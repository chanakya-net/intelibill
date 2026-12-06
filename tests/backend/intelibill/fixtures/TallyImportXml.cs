using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Intelibill.Tests.Fixtures;

internal sealed record TallyImportPackage(
    IReadOnlyList<string> EntryNames,
    XDocument Masters,
    XDocument Vouchers);

internal static class TallyImportXml
{
    internal const string MastersEntryName = "1-masters.xml";
    internal const string VouchersEntryName = "2-vouchers.xml";

    internal static TallyImportPackage ReadPackage(byte[] zipBytes)
    {
        using var stream = new MemoryStream(zipBytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var names = archive.Entries.Select(entry => entry.FullName).ToList();

        var mastersEntry = archive.GetEntry(MastersEntryName)
            ?? throw new InvalidOperationException($"Missing {MastersEntryName} in Tally export zip.");
        var vouchersEntry = archive.GetEntry(VouchersEntryName)
            ?? throw new InvalidOperationException($"Missing {VouchersEntryName} in Tally export zip.");

        return new TallyImportPackage(names, ParseEntry(mastersEntry), ParseEntry(vouchersEntry));
    }

    internal static XDocument ReadMasters(byte[] zipBytes) => ReadPackage(zipBytes).Masters;

    internal static XDocument ReadVouchers(byte[] zipBytes) => ReadPackage(zipBytes).Vouchers;

    internal static XElement SingleVoucher(XDocument vouchersDocument, string voucherType) =>
        vouchersDocument.Descendants("VOUCHER")
            .Single(v => string.Equals((string?)v.Attribute("VCHTYPE"), voucherType, StringComparison.Ordinal));

    internal static List<(string Ledger, decimal Amount, bool IsDebit)> ReadVoucherLines(XElement voucher)
    {
        var result = new List<(string Ledger, decimal Amount, bool IsDebit)>();
        foreach (var entry in voucher.Elements("ALLLEDGERENTRIES.LIST"))
        {
            var ledger = entry.Element("LEDGERNAME")!.Value;
            var signedAmount = decimal.Parse(entry.Element("AMOUNT")!.Value, CultureInfo.InvariantCulture);
            var isDebit = entry.Element("ISDEEMEDPOSITIVE")!.Value == "Yes";
            if (isDebit && signedAmount >= 0m)
            {
                throw new InvalidOperationException($"Debit line {ledger} must have a negative amount, got {signedAmount}.");
            }

            if (!isDebit && signedAmount <= 0m)
            {
                throw new InvalidOperationException($"Credit line {ledger} must have a positive amount, got {signedAmount}.");
            }

            result.Add((ledger, Math.Abs(signedAmount), isDebit));
        }

        return result;
    }

    internal static Dictionary<string, (string Parent, bool IsBillWiseOn)> ReadLedgerMasters(XDocument mastersDocument) =>
        mastersDocument.Descendants("LEDGER")
            .ToDictionary(
                ledger => (string)ledger.Attribute("NAME")!,
                ledger => (
                    ledger.Element("PARENT")!.Value,
                    ledger.Element("ISBILLWISEON")!.Value == "Yes"),
                StringComparer.Ordinal);

    private static XDocument ParseEntry(ZipArchiveEntry entry)
    {
        using var entryStream = entry.Open();
        using var reader = new StreamReader(entryStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return XDocument.Parse(reader.ReadToEnd(), LoadOptions.None);
    }
}
