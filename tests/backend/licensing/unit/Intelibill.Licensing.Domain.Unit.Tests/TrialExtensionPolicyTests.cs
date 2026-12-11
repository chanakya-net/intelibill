using Intelibill.Licensing.Domain.Policies;

namespace Intelibill.Licensing.Domain.Unit.Tests;

public sealed class TrialExtensionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2028, 1, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CurrentEnd = Now.AddDays(3);

    [Fact]
    public void AnEndLaterThanTheCurrentEndAndNowIsValid()
    {
        Assert.True(TrialExtensionPolicy.ValidEnd(CurrentEnd.AddDays(7), CurrentEnd, Now));
    }

    [Fact]
    public void AnEndThatDoesNotMoveForwardIsRefused()
    {
        Assert.False(TrialExtensionPolicy.ValidEnd(CurrentEnd, CurrentEnd, Now));
        Assert.False(TrialExtensionPolicy.ValidEnd(CurrentEnd.AddDays(-1), CurrentEnd, Now));
    }

    [Fact]
    public void AnEndInThePastIsRefusedEvenWhenItPassesTheCurrentEnd()
    {
        var expired = Now.AddDays(-5);

        Assert.False(TrialExtensionPolicy.ValidEnd(expired.AddDays(1), expired, Now));
    }

    [Fact]
    public void AnEndBeyondStorageResolutionOrTheSupportedRangeIsNotSupported()
    {
        Assert.False(TrialExtensionPolicy.Supports(Now.AddTicks(1)));
        Assert.False(TrialExtensionPolicy.Supports(new DateTimeOffset(9999, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.True(TrialExtensionPolicy.Supports(Now));
    }
}
