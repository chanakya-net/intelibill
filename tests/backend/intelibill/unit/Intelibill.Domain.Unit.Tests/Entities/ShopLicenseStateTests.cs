using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class ShopLicenseStateTests
{
    private static readonly DateTimeOffset Activated = new(2026, 11, 29, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NewProjection_IsObserveOnly()
    {
        var state = new ShopLicenseState { ShopId = Guid.NewGuid(), AccountId = Guid.NewGuid() };

        Assert.Null(state.EnforcementActivatedAt);
    }

    [Fact]
    public void ActivateEnforcement_RecordsTheActivationTime()
    {
        var state = new ShopLicenseState { ShopId = Guid.NewGuid() };

        var result = state.ActivateEnforcement(Activated);

        Assert.False(result.IsError);
        Assert.Equal(Activated, state.EnforcementActivatedAt);
    }

    [Fact]
    public void ActivateEnforcement_Again_KeepsTheFirstActivation()
    {
        var state = new ShopLicenseState { ShopId = Guid.NewGuid() };
        state.ActivateEnforcement(Activated);

        var later = state.ActivateEnforcement(Activated.AddDays(1));
        var same = state.ActivateEnforcement(Activated);

        Assert.Equal("LicenceEnforcement.AlreadyActivated", later.FirstError.Code);
        Assert.Equal("LicenceEnforcement.AlreadyActivated", same.FirstError.Code);
        Assert.Equal(Activated, state.EnforcementActivatedAt);
    }

    [Fact]
    public void ApplyingANewHead_KeepsTheActivation()
    {
        var state = new ShopLicenseState { ShopId = Guid.NewGuid() };
        state.ActivateEnforcement(Activated);

        state.Apply(2, Activated.AddHours(1), "Active", Guid.NewGuid(), "Paid", Activated, Activated.AddDays(30),
            Activated.AddDays(30), 1, 3, Guid.NewGuid());

        Assert.Equal(Activated, state.EnforcementActivatedAt);
    }
}
