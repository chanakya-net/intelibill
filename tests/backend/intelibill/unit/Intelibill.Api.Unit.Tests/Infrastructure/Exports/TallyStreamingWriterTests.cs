using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.Exports.Streaming;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class TallyStreamingWriterTests
{
    private static TallyExportXml CreateSut() => new(new AccountingVoucherValidator(), new TallyExportTracking(null!));

    [Theory]
    [InlineData("Green Mart")]
    [InlineData(null)]
    public void TallyEnvelopeWriter_WritePayloadEnvelope_MatchesDomBytesExactly(string? companyName)
    {
        var payload1 = new XElement("LEDGER", new XAttribute("NAME", "Cash"), new XElement("PARENT", "Cash-in-Hand"));
        var payload2 = new XElement("LEDGER", new XAttribute("NAME", "Sales"), new XElement("PARENT", "Sales Accounts"));
        var payloads = new[] { payload1, payload2 };

        var expectedDocument = TallyEnvelopeWriter.Build(
            TallyEnvelopeWriter.AllMastersReportName,
            companyName,
            "1",
            payloads.Select(TallyLedgerBuilder.BuildTallyMessage));
        var expectedBytes = TallyEnvelopeWriter.ToUtf8Bytes(expectedDocument);

        using var streamed = new MemoryStream();
        TallyEnvelopeWriter.WritePayloadEnvelope(
            streamed,
            TallyEnvelopeWriter.AllMastersReportName,
            companyName,
            "1",
            payloads);

        Assert.Equal(expectedBytes, streamed.ToArray());
    }

    [Fact]
    public void TallyExportPackage_WriteToStream_ProducesIdenticalZipEntriesAndHashes()
    {
        var timestamp = new DateTimeOffset(2026, 5, 10, 14, 30, 5, TimeSpan.Zero);
        var masterPayload = new XElement("LEDGER", new XAttribute("NAME", "Cash"), new XElement("PARENT", "Cash-in-Hand"));
        var voucherPayload = new XElement("VOUCHER", new XAttribute("VCHTYPE", "Sales"), new XElement("VOUCHERNUMBER", "INV-1"));

        var expectedZip = TallyExportPackage.Build(
            TallyEnvelopeWriter.Build(
                TallyEnvelopeWriter.AllMastersReportName,
                "Shop A",
                "1",
                [TallyLedgerBuilder.BuildTallyMessage(masterPayload)]),
            TallyEnvelopeWriter.Build(
                TallyEnvelopeWriter.VouchersReportName,
                "Shop A",
                "1",
                [TallyLedgerBuilder.BuildTallyMessage(voucherPayload)]),
            timestamp);

        using var streamedZip = new MemoryStream();
        TallyExportPackage.WriteToStream(
            streamedZip,
            entry => TallyEnvelopeWriter.WritePayloadEnvelope(
                entry, TallyEnvelopeWriter.AllMastersReportName, "Shop A", "1", [masterPayload]),
            entry => TallyEnvelopeWriter.WritePayloadEnvelope(
                entry, TallyEnvelopeWriter.VouchersReportName, "Shop A", "1", [voucherPayload]),
            timestamp);

        using var expectedArchive = new ZipArchive(new MemoryStream(expectedZip), ZipArchiveMode.Read);
        using var actualArchive = new ZipArchive(new MemoryStream(streamedZip.ToArray()), ZipArchiveMode.Read);

        Assert.Equal(
            expectedArchive.Entries.Select(e => e.FullName).ToArray(),
            actualArchive.Entries.Select(e => e.FullName).ToArray());

        foreach (var entryName in new[] { TallyExportPackage.MastersEntryName, TallyExportPackage.VouchersEntryName })
        {
            var expectedEntryBytes = ReadZipEntry(expectedArchive, entryName);
            var actualEntryBytes = ReadZipEntry(actualArchive, entryName);
            Assert.Equal(expectedEntryBytes, actualEntryBytes);
            Assert.Equal(SHA256.HashData(expectedEntryBytes), SHA256.HashData(actualEntryBytes));
        }
    }

    [Theory]
    [InlineData(TallyExportScope.All)]
    [InlineData(TallyExportScope.Masters)]
    [InlineData(TallyExportScope.Vouchers)]
    public async Task TallyExportXml_WriteToStreamAsync_MatchesRenderAsyncOutputAndMetadata(TallyExportScope scope)
    {
        var sut = CreateSut();
        var request = new TallyRenderRequest(
            Guid.NewGuid(),
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 31),
            scope,
            TallyExportMode.Full,
            new DateTimeOffset(2026, 5, 31, 18, 0, 0, TimeSpan.Zero),
            BatchId: null);

        var source1 = CreatePreparedExport(scope);
        var rendered = await sut.RenderAsync(request, source1, CancellationToken.None);
        Assert.False(rendered.IsError);

        var source2 = CreatePreparedExport(scope);
        using var destination = new MemoryStream();
        var streamed = await sut.WriteToStreamAsync(request, source2, destination, CancellationToken.None);
        Assert.False(streamed.IsError);

        Assert.Equal(rendered.Value.File.ContentType, streamed.Value.Metadata.ContentType);
        Assert.Equal(rendered.Value.File.FileName, streamed.Value.Metadata.FileName);
        Assert.Equal(rendered.Value.File.MasterCount, streamed.Value.Metadata.MasterCount);
        Assert.Equal(rendered.Value.File.VoucherCount, streamed.Value.Metadata.VoucherCount);
        Assert.Equal(rendered.Value.File.AlterCount, streamed.Value.Metadata.AlterCount);
        Assert.Equal(rendered.Value.File.CancelCount, streamed.Value.Metadata.CancelCount);

        var actualBytes = destination.ToArray();
        Assert.Equal(rendered.Value.File.Content, actualBytes);
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(rendered.Value.File.Content)),
            Convert.ToHexStringLower(SHA256.HashData(actualBytes)));
    }

    [Fact]
    public void TallyOpeningBalanceStreamWriter_WriteToStream_MatchesXmlWriterExactly()
    {
        var balances = new TallyOpeningBalances(
            new DateOnly(2026, 4, 1),
            [
                new TallyOpeningParty(
                    "Customer",
                    Guid.NewGuid(),
                    "Acme Corp",
                    null,
                    "29",
                    "Unregistered",
                    1500m,
                    [new TallyOpeningBill("INV-OLD-1", new DateOnly(2026, 3, 25), 1500m)]),
            ],
            2500m,
            [new TallyOpeningBank(Guid.NewGuid(), "HDFC Bank - 1234")],
            []);

        var profile = new TallyProfileDto(
            "Green Mart",
            "AccountsOnly",
            "CashLedger",
            "Single",
            "Main Location",
            new Dictionary<string, string>(),
            1,
            []);

        var expectedLedger = new TallyLedgerResolver(profile, [], TallyExportScope.OpeningBalances);
        var expectedBytes = TallyEnvelopeWriter.ToUtf8Bytes(TallyOpeningBalanceXmlWriter.ToXml(balances, expectedLedger));

        var actualLedger = new TallyLedgerResolver(profile, [], TallyExportScope.OpeningBalances);
        using var actualStream = new MemoryStream();
        var result = TallyOpeningBalanceStreamWriter.WriteToStream(balances, actualLedger, actualStream, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("application/xml", result.Value.ContentType);
        Assert.Equal("tally-opening-balances-2026-04-01.xml", result.Value.FileName);
        Assert.Equal(expectedBytes, actualStream.ToArray());
    }

    [Fact]
    public void TallyEnvelopeWriter_WhenCancelled_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var payloads = new[] { new XElement("LEDGER", new XAttribute("NAME", "Cash")) };
        using var stream = new MemoryStream();

        Assert.Throws<OperationCanceledException>(() => TallyEnvelopeWriter.WritePayloadEnvelope(
            stream,
            TallyEnvelopeWriter.AllMastersReportName,
            "Green Mart",
            "1",
            payloads,
            cancellationToken: cts.Token));
    }

    private static TallyPreparedExport CreatePreparedExport(TallyExportScope scope)
    {
        var profile = new TallyProfileDto(
            "Green Mart",
            "AccountsOnly",
            "CashLedger",
            "Single",
            "Main Location",
            new Dictionary<string, string>(),
            1,
            []);
        var ledgers = new TallyLedgerResolver(profile, [], scope);
        ledgers.Ledger("Cash", "", "Cash", "Cash-in-Hand");
        ledgers.Ledger("Sales", "", "Sales", "Sales Accounts");

        var voucher = new AccountingVoucher(
            Guid.Parse("11111111-1111-4111-8111-111111111111").ToString("D"),
            "INV-001",
            "Sales",
            new DateOnly(2026, 5, 10),
            "INV-001",
            new DateOnly(2026, 5, 10),
            "Cash sale",
            [
                new AccountingVoucherLine("Cash", 500m, true),
                new AccountingVoucherLine("Sales", 500m, false),
            ])
        {
            PartyLedger = "Cash",
        };

        return new TallyPreparedExport(ledgers, [voucher], new HashSet<string>(StringComparer.Ordinal), []);
    }

    private static byte[] ReadZipEntry(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName);
        Assert.NotNull(entry);
        using var entryStream = entry.Open();
        using var copy = new MemoryStream();
        entryStream.CopyTo(copy);
        return copy.ToArray();
    }
}
