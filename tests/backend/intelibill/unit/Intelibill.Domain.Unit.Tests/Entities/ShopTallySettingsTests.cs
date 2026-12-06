using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class ShopTallySettingsTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ActorId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static ShopTallySettings CreateSut() => ShopTallySettings.Create(ShopId);

    [Fact]
    public void ChangeCompanyName_TrimsAndBumpsVersion()
    {
        var sut = CreateSut();

        var result = sut.ChangeCompanyName("  Green Mart Retail  ", ActorId, Now);

        Assert.False(result.IsError);
        Assert.True(result.Value);
        Assert.Equal("Green Mart Retail", sut.CompanyName);
        Assert.Equal(1, sut.Version);
        Assert.Equal(Now, sut.UpdatedAt);
        Assert.Equal(ActorId, sut.UpdatedByUserId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ChangeCompanyName_BlankOnInitial_ReturnsFalseWithoutBumpingVersion(string? blank)
    {
        var sut = CreateSut();

        var result = sut.ChangeCompanyName(blank, ActorId, Now);

        Assert.False(result.IsError);
        Assert.False(result.Value);
        Assert.Null(sut.CompanyName);
        Assert.Equal(0, sut.Version);
        Assert.Null(sut.UpdatedAt);
        Assert.Null(sut.UpdatedByUserId);
    }

    [Fact]
    public void ChangeCompanyName_BlankAfterConfigured_ClearsToNullAndBumpsVersion()
    {
        var sut = CreateSut();
        sut.ChangeCompanyName("Green Mart Retail", ActorId, Now);
        var later = Now.AddMinutes(5);

        var result = sut.ChangeCompanyName("   ", ActorId, later);

        Assert.False(result.IsError);
        Assert.True(result.Value);
        Assert.Null(sut.CompanyName);
        Assert.Equal(2, sut.Version);
        Assert.Equal(later, sut.UpdatedAt);
    }

    [Fact]
    public void ChangeCompanyName_UnchangedValue_ReturnsFalseWithoutBumpingVersion()
    {
        var sut = CreateSut();
        sut.ChangeCompanyName("Green Mart Retail", ActorId, Now);

        var result = sut.ChangeCompanyName("  Green Mart Retail  ", ActorId, Now.AddMinutes(1));

        Assert.False(result.IsError);
        Assert.False(result.Value);
        Assert.Equal(1, sut.Version);
    }

    [Fact]
    public void ChangeCompanyName_AtMaxLength_Succeeds()
    {
        var sut = CreateSut();
        var maxName = new string('A', ShopTallySettings.MaxCompanyNameLength);

        var result = sut.ChangeCompanyName(maxName, ActorId, Now);

        Assert.False(result.IsError);
        Assert.True(result.Value);
        Assert.Equal(maxName, sut.CompanyName);
    }

    [Fact]
    public void ChangeCompanyName_ExceedingMaxLength_ReturnsTooLongError()
    {
        var sut = CreateSut();
        var tooLong = new string('A', ShopTallySettings.MaxCompanyNameLength + 1);

        var result = sut.ChangeCompanyName(tooLong, ActorId, Now);

        Assert.True(result.IsError);
        Assert.Equal(Errors.TallySettings.CompanyNameTooLong.Code, result.FirstError.Code);
        Assert.Equal(0, sut.Version);
    }

    [Theory]
    [InlineData("Green\nMart")]
    [InlineData("Green\tMart")]
    [InlineData("Green\0Mart")]
    [InlineData("\rGreen Mart")]
    public void ChangeCompanyName_WithControlCharacter_ReturnsInvalidError(string invalid)
    {
        var sut = CreateSut();

        var result = sut.ChangeCompanyName(invalid, ActorId, Now);

        Assert.True(result.IsError);
        Assert.Equal(Errors.TallySettings.CompanyNameInvalid.Code, result.FirstError.Code);
        Assert.Equal(0, sut.Version);
    }
}
