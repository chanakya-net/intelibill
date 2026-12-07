using Intelibill.Application.Features.Exports.Tally;
using Xunit;

namespace Intelibill.Application.Unit.Tests.Features.Exports.Tally;

public sealed class TallyExportDiffTests
{
    private static readonly DateOnly Date = new(2026, 11, 1);

    [Fact]
    public void OnlyNew_SkipsIdenticalPicksAlterForChangedAndCancelsVoided()
    {
        var previous = new[]
        {
            new TallyVoucherState("same", "abc", "1", "Sales", Date, TallyExportAction.Create),
            new TallyVoucherState("changed", "abc", "2", "Payment", Date, TallyExportAction.Create),
            new TallyVoucherState("voided", "abc", "3", "Payment", Date, TallyExportAction.Create),
            new TallyVoucherState("outside-range", "abc", "4", "Receipt", Date, TallyExportAction.Create),
        };
        var current = new[]
        {
            previous[0],
            previous[1] with { Hash = "def" },
            new TallyVoucherState("new", "abc", "5", "Contra", Date, TallyExportAction.Create),
        };

        var actions = TallyExportDiff.Build(current, previous, new HashSet<string> { "voided" }, TallyExportMode.OnlyNew);

        Assert.Equal(TallyExportAction.Alter, actions["changed"]);
        Assert.Equal(TallyExportAction.Cancel, actions["voided"]);
        Assert.Equal(TallyExportAction.Create, actions["new"]);
        Assert.Equal(3, actions.Count);
    }

    [Fact]
    public void Full_PreservesIdentityForUnchangedPreviouslyTrackedVoucher()
    {
        var voucher = new TallyVoucherState("known", "abc", "1", "Sales", Date, TallyExportAction.Create);

        var actions = TallyExportDiff.Build([voucher], [voucher], new HashSet<string>(), TallyExportMode.Full);

        Assert.Equal(TallyExportAction.Alter, actions["known"]);
    }
}
