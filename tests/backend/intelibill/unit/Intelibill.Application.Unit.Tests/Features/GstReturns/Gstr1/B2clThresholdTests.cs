using Intelibill.Application.Features.GstReturns.Gstr1;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr1;

public sealed class B2clThresholdTests
{
    [Theory]
    [InlineData(2024, 7, 31, 250_000.00, false)]
    [InlineData(2024, 7, 31, 250_000.01, true)]
    [InlineData(2024, 8, 1, 100_000.00, false)]
    [InlineData(2024, 8, 1, 100_000.01, true)]
    [InlineData(2026, 11, 15, 100_000.00, false)]
    [InlineData(2026, 11, 15, 100_000.01, true)]
    public void IsLarge_AppliesDatedStrictGreaterThanThreshold(
        int year,
        int month,
        int day,
        double value,
        bool expected)
    {
        var date = new DateOnly(year, month, day);
        Assert.Equal(expected, B2clThreshold.IsLarge(date, (decimal)value));
    }
}
