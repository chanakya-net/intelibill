using Intelibill.Domain.Common;

namespace Intelibill.Domain.Unit.Tests.Common;

public class HsnCodeTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(" 8471 ", "8471")]
    [InlineData("998719", "998719")]
    public void Normalize_TrimsAndConvertsBlankToNull(string? input, string? expected)
    {
        Assert.Equal(expected, HsnCode.Normalize(input));
    }

    [Theory]
    [InlineData("8471")]
    [InlineData(" 8471 ")]
    [InlineData("847130")]
    [InlineData("84713010")]
    public void IsWellFormed_AcceptsFourSixOrEightAsciiDigits(string input)
    {
        Assert.True(HsnCode.IsWellFormed(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("123456789")]
    [InlineData("847A")]
    [InlineData("84 71")]
    [InlineData("८४७१")]
    public void IsWellFormed_RefusesInvalidLengthsAndNonAsciiDigits(string? input)
    {
        Assert.False(HsnCode.IsWellFormed(input));
    }

    [Theory]
    [InlineData("8471", 4, true)]
    [InlineData("8471", 6, false)]
    [InlineData("847130", 4, true)]
    [InlineData("847130", 6, true)]
    [InlineData("84713010", 6, true)]
    [InlineData("84713", 4, false)]
    [InlineData(null, 4, false)]
    [InlineData("   ", 4, false)]
    public void HasAtLeastDigits_EnforcesWellFormedAndMinimumLength(string? input, int minimumDigits, bool expected)
    {
        Assert.Equal(expected, HsnCode.HasAtLeastDigits(input, minimumDigits));
    }
}
