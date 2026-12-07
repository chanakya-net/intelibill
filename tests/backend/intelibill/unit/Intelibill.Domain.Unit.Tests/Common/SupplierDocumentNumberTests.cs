using Intelibill.Domain.Common;

namespace Intelibill.Domain.Unit.Tests.Common;

public class SupplierDocumentNumberTests
{
    [Theory]
    [InlineData("INV/001", "INV1")]
    [InlineData("inv-1", "INV1")]
    [InlineData("INV 0001", "INV1")]
    [InlineData(@"ab\001.cd_0007", "AB1CD7")]
    [InlineData("FY000X00012Z", "FY0X12Z")]
    [InlineData("0000000000000000000000001234567891234567", "1234567891234567")]
    [InlineData(" a\t/b ", "AB")]
    [InlineData("A#B", "A#B")]
    [InlineData(" - / _ . ", "")]
    [InlineData(null, "")]
    public void Normalizes_the_printed_document_number(string? printed, string expected) =>
        Assert.Equal(expected, SupplierDocumentNumber.Normalize(printed));
}
