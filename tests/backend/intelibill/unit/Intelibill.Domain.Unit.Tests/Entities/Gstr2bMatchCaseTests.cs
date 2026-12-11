using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class Gstr2bMatchCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SupplierFlag_LeavesCaseOpen()
    {
        var item = CreateSut();
        var flagged = item.FlagSupplier("Ask supplier to verify", item.OpenedBy, Now);

        Assert.False(flagged.IsError);
        Assert.True(item.SupplierFlagged);
        Assert.Equal(Gstr2bCaseStatus.Open, item.Status);
        Assert.Null(item.Resolution);
    }

    [Fact]
    public void ResolveCase_RequiresReasonAndRejectsFurtherActions()
    {
        var item = CreateSut();
        var failed = item.MarkIneligible(Gstr2bIneligibilityReason.Section175, " ", item.OpenedBy, Now);
        Assert.Equal("Gstr2b.ReasonRequired", failed.FirstError.Code);

        var marked = item.MarkIneligible(Gstr2bIneligibilityReason.Section175, "  Blocked credit  ", item.OpenedBy, Now);
        Assert.False(marked.IsError);
        Assert.Equal("Blocked credit", item.ResolutionReason);
        Assert.Equal(Gstr2bCaseStatus.Resolved, item.Status);
        Assert.Equal("Gstr2b.CaseAlreadyResolved", item.FlagSupplier("Follow up", item.OpenedBy, Now).FirstError.Code);
    }

    [Fact]
    public void ReopeningAnExplicitPair_ClearsItsLinkedEvidence()
    {
        var item = CreateSut();
        var line = Guid.NewGuid();
        var bill = Guid.NewGuid();
        var hash = new string('a', 64);
        var linked = item.LinkToBill(line, bill, hash, "Same invoice", item.OpenedBy, Now);
        Assert.False(linked.IsError);
        Assert.Equal(line, item.LinkedGstr2bLineId);
        Assert.Equal(bill, item.LinkedSupplierBillId);
        Assert.Equal(hash, item.LinkedEvidenceHash);

        var reopened = item.Reopen(Gstr2bMatchOutcome.OnlyIn2B, Now);
        Assert.False(reopened.IsError);
        Assert.Equal(Gstr2bCaseStatus.Open, item.Status);
        Assert.Null(item.LinkedGstr2bLineId);
        Assert.Null(item.LinkedSupplierBillId);
        Assert.Null(item.LinkedEvidenceHash);
        Assert.Null(item.Resolution);
    }

    [Fact]
    public void Deferral_MustBeToALaterMonth()
    {
        var item = CreateSut();
        var blocked = item.Defer(item.ReturnPeriod, "Waiting for supplier", item.OpenedBy, Now);
        Assert.Equal("Gstr2b.ActionNotAllowed", blocked.FirstError.Code);

        var deferred = item.Defer(new GstReturnMonth(202611), "Waiting for supplier", item.OpenedBy, Now);
        Assert.False(deferred.IsError);
        Assert.Equal(new GstReturnMonth(202611), item.DeferredToPeriod);
    }

    [Fact]
    public void AutoResolve_RequiresAnExactMatch()
    {
        var item = CreateSut();
        var refused = item.AutoResolve(Gstr2bMatchOutcome.OnlyIn2B, item.OpenedBy, Now);
        Assert.Equal("Gstr2b.ActionNotAllowed", refused.FirstError.Code);

        var resolved = item.AutoResolve(Gstr2bMatchOutcome.Matched, item.OpenedBy, Now);
        Assert.False(resolved.IsError);
        Assert.Equal(Gstr2bMatchOutcome.Matched, item.CurrentOutcome);
        Assert.Equal(Gstr2bCaseAction.AutoResolved, item.Resolution);
    }

    private static Gstr2bMatchCase CreateSut()
    {
        const string supplier = "29AAACR5055K1ZB";
        var key = new Gstr2bPeriodKey(Guid.NewGuid(), "29ABCTY1234D1ZA", new GstReturnMonth(202610));
        return Gstr2bMatchCase.Open(key, supplier + "|I|INV1|2026", Gstr2bMatchOutcome.OnlyIn2B, (Guid.NewGuid(), null),
            supplier, (Guid.NewGuid(), Now));
    }
}
