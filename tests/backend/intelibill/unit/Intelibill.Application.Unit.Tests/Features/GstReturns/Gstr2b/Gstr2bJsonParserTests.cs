using Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr2b;

public sealed class Gstr2bJsonParserTests
{
    private const string Head = """
        "gstin":"29ABCDE1234F1ZW", "rtnprd":"112026", "gendt":"14-12-2026", "version":"1.0"
        """;
    private const string TradeSection = """
        "b2b":[{"ctin":"29ABCDE1234F1ZW","inv":[{"inum":"INV/0012","dt":"03-11-2026","val":"590.00",
        "pos":29,"rev":"N","itcavl":"Y","itms":[{"itm_det":{"txval":"500.00","iamt":90}}]}]}]
        """;

    [Fact]
    public void ReadsEnvelopeAndNestedAmountAliases()
    {
        var result = Gstr2bJsonParser.Parse($$"""{"chksum":"xyz","data":{ {{Head}},"docdata":{ {{TradeSection}} } } }""");

        Assert.False(result.IsError);
        var item = Assert.Single(result.Value.Documents);
        Assert.Equal(new GstReturnMonth(202611), result.Value.ReturnPeriod);
        Assert.Equal(new DateOnly(2026, 12, 14), result.Value.GeneratedOn);
        Assert.Equal("29", item.PlaceOfSupplyStateCode);
        Assert.Equal(500m, item.Amounts.TaxableValue);
        Assert.Equal(90m, item.Amounts.Igst);
    }

    [Fact]
    public void RefusesPopulatedUnsupportedSectionsRatherThanImportingPartialDocuments()
    {
        Assert.True(Parse(TradeSection + ""","ecom":[{"document":"ECO-1"}]""").IsError);
        Assert.True(Parse(""" "impga":[{"boenum":123}] """).IsError);
        Assert.False(Parse(TradeSection + ""","ecom":[]""").IsError);
    }

    [Fact]
    public void RejectsMalformedKnownSectionsAndInvalidMoney()
    {
        var malformedSections = new[]
        {
            "\"b2b\":{}",
            "\"b2b\":[{}]",
            TradeSection.Replace("\"iamt\":90", "\"iamt\":\"invalid\"", StringComparison.Ordinal),
            TradeSection.Replace("\"500.00\"", "\"500.005\"", StringComparison.Ordinal),
            TradeSection.Replace("\"500.00\"", "\"-500.00\"", StringComparison.Ordinal),
        };

        Assert.All(malformedSections, section => Assert.True(Parse(section).IsError));
    }

    [Theory]
    [InlineData(""" "txval":501, "igst":90 """, """ {"txval":500,"igst":90} """)]
    [InlineData(""" "txval":500, "igst":91 """, """ {"txval":500,"igst":90} """)]
    [InlineData(""" "txval":500, "igst":90, "cess":1 """, """ {"txval":500,"igst":90} """)]
    [InlineData(""" "txval":500, "igst":90 """, """ {"txval":500,"igst":80},{"igst":10} """)]
    [InlineData(""" "txval":500, "igst":90 """, """ {"txval":400,"igst":90},{"txval":100,"rt":5} """)]
    [InlineData(""" "txval":500, "cgst":45 """, """ {"txval":500,"cgst":45} """)]
    public void RejectsContradictoryOrIncompleteItemAmounts(string totals, string items)
    {
        Assert.True(Parse(ItemSection(totals, items)).IsError);
    }

    [Fact]
    public void ReconcilesSparseMixedRatesAndZeroTaxRows()
    {
        var result = Parse(ItemSection(
            """ "txval":500, "igst":45, "cgst":22.5, "sgst":22.5, "cess":0 """,
            """ {"txval":250,"igst":45},{"txval":150,"cgst":22.5,"sgst":22.5},{"txval":100,"rt":0} """));

        Assert.False(result.IsError);
        Assert.Equal(new Gstr2bAmounts(500m, 45m, 22.5m, 22.5m, 0m), Assert.Single(result.Value.Documents).Amounts);
    }

    [Theory]
    [InlineData(""" "txval":500, "igst":0, "cgst":0, "sgst":0, "cess":0 """, """ {"txval":500} """, 0)]
    [InlineData(""" "txval":500, "cgst":45, "sgst":0 """, """ {"txval":500,"cgst":45} """, 45)]
    public void OmittedItemTaxAmountsMayBeZeroWhenTheDocumentExplicitlyReportsZero(
        string totals,
        string items,
        int expectedCgst)
    {
        var result = Parse(ItemSection(totals, items));

        Assert.False(result.IsError);
        Assert.Equal(new Gstr2bAmounts(500m, 0m, expectedCgst, 0m, 0m), Assert.Single(result.Value.Documents).Amounts);
    }

    [Theory]
    [InlineData("01-01-0001", "03-11-2026")]
    [InlineData("03-11-2026", "30-06-2017")]
    public void RefusesCurrentOrOriginalDocumentDatesBeforeGst(string documentDate, string originalDate)
    {
        var result = Parse($$"""
            "b2ba":[{"ctin":"29ABCDE1234F1ZW","inv":[{"inum":"INV-12","dt":"{{documentDate}}",
                "oinum":"INV-11","oidt":"{{originalDate}}","val":590,"pos":"29","rev":"N","itcavl":"Y","txval":500,"igst":90}]}]
            """);
        Assert.False(result.IsError);

        var validation = Gstr2bStatementValidator.Validate(result.Value, "29ABCDE1234F1ZW", new GstReturnMonth(202611));

        Assert.True(validation.IsError);
        Assert.Equal("Gstr2b.InvalidStatementDocuments", validation.FirstError.Code);
    }

    [Fact]
    public void UnknownItcAvailabilityCannotBecomeAvailable()
    {
        var result = Parse(TradeSection.Replace("\"Y\"", "\"NEW\"", StringComparison.Ordinal));

        Assert.False(result.IsError);
        Assert.Equal(Gstr2bItcAvailability.Unknown, Assert.Single(result.Value.Documents).ItcAvailability);
    }

    [Fact]
    public void ReadsIsdCreditNotesAndNestedSezBillsOfEntry()
    {
        var result = Parse("""
            "isda":[{"ctin":"29ABCDE1234F1ZW","doclist":[{"doctyp":"ISDC","docnum":"CN-1","docdt":"02-11-2026",
                "odocnum":"CN-0","odocdt":"01-11-2026","itcelg":"Y","igst":75}]}],
            "impgsez":[{"ctin":"29ABCDE1234F1ZW","boe":[{"boenum":12345,"boedt":"15-11-2026","txval":500,"igst":90}]}]
            """);

        Assert.False(result.IsError);
        Assert.Collection(
            result.Value.Documents,
            document =>
            {
                Assert.Equal(Gstr2bSection.Isda, document.Section);
                Assert.Equal(Gstr2bDocumentKind.CreditNote, document.DocumentKind);
                Assert.Equal("CN-0", document.OriginalDocumentNumber);
                Assert.Equal(75m, document.Amounts.Igst);
            },
            document =>
            {
                Assert.Equal(Gstr2bSection.ImpgSez, document.Section);
                Assert.Equal("12345", document.DocumentNumber);
                Assert.Equal(90m, document.Amounts.Igst);
            });
    }

    [Theory]
    [InlineData(""" "\u0000" """)]
    [InlineData(""" "\ud800" """)]
    public void RejectsUnicodeThatCannotRoundTripInDocumentFields(string invalidText)
    {
        var section = TradeSection.Replace(
            "\"ctin\":",
            $"\"trdnm\":{invalidText},\"ctin\":",
            StringComparison.Ordinal);

        Assert.True(Parse(section).IsError);
    }

    [Fact]
    public void PreservesAmendedNoteReferenceAndSumsRates()
    {
        var result = Parse("""
            "cdnra":[{"ctin":"29ABCDE1234F1ZW","nt":[{"typ":"D","ntnum":"DN-2","dt":"03-11-2026","val":590,
            "pos":"29","rev":"N","itcavl":"T","onttyp":"D","ontnum":"DN-1","ontdt":"02-11-2026",
            "items":[{"txval":250,"cgst":22.5,"sgst":22.5},{"txval":250,"cgst":22.5,"sgst":22.5}]}]}]
            """);

        Assert.False(result.IsError);
        var document = Assert.Single(result.Value.Documents);
        Assert.Equal(Gstr2bDocumentKind.DebitNote, document.DocumentKind);
        Assert.Equal(Gstr2bItcAvailability.Temporary, document.ItcAvailability);
        Assert.Equal("DN-1", document.OriginalDocumentNumber);
        Assert.Equal(new DateOnly(2026, 11, 2), document.OriginalDocumentDate);
        Assert.Equal(new Gstr2bAmounts(500m, 0m, 45m, 45m, 0m), document.Amounts);
    }

    [Fact]
    public void KeepsRejectedAndReversalRowsOutOfOrdinaryAvailability()
    {
        var result = Gstr2bJsonParser.Parse($$"""
            { {{Head}}, "docRejdata": { {{TradeSection}} }, "docdata":{"itcrev":[{ {{TradeSection}} }]} }
            """);

        Assert.False(result.IsError);
        Assert.Equal(
            [Gstr2bItcAvailability.Reversal, Gstr2bItcAvailability.Rejected],
            result.Value.Documents.Select(document => document.ItcAvailability));
    }

    [Fact]
    public void ValidatesRequestedRecipientAndMonth()
    {
        var result = Parse(TradeSection);
        Assert.False(result.IsError);

        Assert.False(Gstr2bStatementValidator.Validate(result.Value, "29abcde1234f1zw", new GstReturnMonth(202611)).IsError);
        Assert.True(Gstr2bStatementValidator.Validate(result.Value, "27ABCDE1234F1Z0", new GstReturnMonth(202611)).IsError);
        Assert.True(Gstr2bStatementValidator.Validate(result.Value, "29ABCDE1234F1ZW", new GstReturnMonth(202610)).IsError);
    }

    private static string ItemSection(string totals, string items) =>
        $$"""
        "b2b":[{"ctin":"29ABCDE1234F1ZW","inv":[{"inum":"INV-12","dt":"03-11-2026","val":590,
            "pos":"29","rev":"N","itcavl":"Y",{{totals}},"items":[{{items}}]}]}]
        """;

    private static ErrorOr.ErrorOr<Gstr2bStatement> Parse(string sections) =>
        Gstr2bJsonParser.Parse($$"""{ {{Head}}, "docdata":{ {{sections}} } }""");
}
