using System.Xml.Linq;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

/// <summary>Checks the original TallyPrime QA files independently of the current exporter.</summary>
public sealed class SalesTallyGoldenTests
{
    [Fact]
    public void HistoricalQaFiles_PreserveManualImportExamples()
    {
        var masters = LoadGolden("qa-sample-masters.xml");
        var vouchers = LoadGolden("qa-sample-vouchers.xml");

        Assert.Equal("All Masters", Assert.Single(masters.Descendants("REPORTNAME")).Value);
        Assert.Equal("Vouchers", Assert.Single(vouchers.Descendants("REPORTNAME")).Value);
        Assert.Equal("Intelibill QA", Assert.Single(vouchers.Descendants("SVCURRENTCOMPANY")).Value);
        var entries = vouchers.Descendants("VOUCHER").ToArray();
        Assert.Equal(9, entries.Length);
        Assert.Equal(9, entries.Select(entry => entry.Attribute("REMOTEID")?.Value).Distinct().Count());
        var ledgers = TallyImportXml.ReadLedgerMasters(masters);
        Assert.All(entries, entry =>
        {
            var lines = TallyImportXml.ReadVoucherLines(entry);
            Assert.Equal(lines.Where(line => line.IsDebit).Sum(line => line.Amount),
                lines.Where(line => !line.IsDebit).Sum(line => line.Amount));
            Assert.All(lines, line => Assert.Contains(line.Ledger, ledgers.Keys));
        });
    }

    private static XDocument LoadGolden(string fileName) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "gst", "tally", fileName));
}
