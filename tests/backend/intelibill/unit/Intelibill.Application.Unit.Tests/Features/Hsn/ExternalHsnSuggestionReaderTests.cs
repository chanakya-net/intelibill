using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Hsn.Queries.LookupHsn;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Unit.Tests.Features.Hsn;

public sealed class ExternalHsnSuggestionReaderTests
{
    [Fact]
    public void Read_ValidPairs_KeepsTheOrderAndParsesTheRateAsANumber()
    {
        var result = ExternalHsnSuggestionReader.Read(
        [
            new ExternalHsnSuggestion("85171300", "18%"),
            new ExternalHsnSuggestion("10063020", "5%"),
            new ExternalHsnSuggestion("10063020", "0%"),
            new ExternalHsnSuggestion("7108", "0.25%")
        ]);

        Assert.Equal(
        [
            new HsnSuggestion("85171300", 18m),
            new HsnSuggestion("10063020", 5m),
            new HsnSuggestion("10063020", 0m),
            new HsnSuggestion("7108", 0.25m)
        ],
        result);
    }

    [Fact]
    public void Read_EmptyList_ReturnsEmpty()
    {
        Assert.Empty(ExternalHsnSuggestionReader.Read([]));
    }

    [Theory]
    [InlineData(null, "18%")]
    [InlineData("", "18%")]
    [InlineData("851", "18%")]
    [InlineData("85171", "18%")]
    [InlineData("851713000", "18%")]
    [InlineData("8517.13.00", "18%")]
    [InlineData("८५१७१३००", "18%")]
    [InlineData("85171300", null)]
    [InlineData("85171300", "")]
    [InlineData("85171300", "18")]
    [InlineData("85171300", "%")]
    [InlineData("85171300", "-5%")]
    [InlineData("85171300", "18 %")]
    [InlineData("85171300", "1e1%")]
    [InlineData("85171300", "1,5%")]
    [InlineData("85171300", "100.01%")]
    public void Read_PairWithAnInvalidCodeOrRate_IsDropped(string? hsnNumber, string? gstRate)
    {
        var result = ExternalHsnSuggestionReader.Read(
        [
            new ExternalHsnSuggestion(hsnNumber, gstRate),
            new ExternalHsnSuggestion("84713010", "18%")
        ]);

        Assert.Equal([new HsnSuggestion("84713010", 18m)], result);
    }

    [Fact]
    public void Read_SamePairWrittenTwice_IsKeptOnce()
    {
        var result = ExternalHsnSuggestionReader.Read(
        [
            new ExternalHsnSuggestion("10063020", "5%"),
            new ExternalHsnSuggestion("10063020", "5.0%"),
            new ExternalHsnSuggestion("10063020", "0%")
        ]);

        Assert.Equal([new HsnSuggestion("10063020", 5m), new HsnSuggestion("10063020", 0m)], result);
    }
}
