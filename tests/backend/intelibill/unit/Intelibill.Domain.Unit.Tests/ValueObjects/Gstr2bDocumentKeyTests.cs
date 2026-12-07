using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.ValueObjects;

public sealed class Gstr2bDocumentKeyTests
{
    [Theory]
    [InlineData("INV/0012", "INV12")]
    [InlineData("  inv-0012  ", "INV12")]
    [InlineData("A-000", "A0")]
    [InlineData("0001/B_0002", "1B2")]
    public void Normalizes_using_the_supplier_document_key(string number, string expected) =>
        Assert.Equal(expected, Gstr2bDocumentKey.NormalizeNumber(number));

    [Fact]
    public void Separates_financial_year_and_document_family()
    {
        const string supplier = "29AAACR5055K1ZB";
        var march = new DateOnly(2026, 3, 31);
        var april = march.AddDays(1);

        Assert.NotEqual(
            Gstr2bDocumentKey.Create(supplier, Gstr2bDocumentKind.Invoice, "1", march),
            Gstr2bDocumentKey.Create(supplier, Gstr2bDocumentKind.Invoice, "1", april));
        Assert.NotEqual(
            Gstr2bDocumentKey.Create(supplier, Gstr2bDocumentKind.Invoice, "1", april),
            Gstr2bDocumentKey.Create(supplier, Gstr2bDocumentKind.CreditNote, "1", april));
    }
}
