using Intelibill.Infrastructure.Services.Exports;
using Xunit;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class TallyOpeningStockTests
{
    [Fact]
    public void OpeningValueUsesRecoverableTaxAtCutoffAndRecordedPhysicalQuantity()
    {
        var asOfQuantity = 1.25m;
        var result = TallyOpeningStock.Value(asOfQuantity, 81.52m, 1.13m);

        Assert.Equal(100.49m, result);
    }
}
