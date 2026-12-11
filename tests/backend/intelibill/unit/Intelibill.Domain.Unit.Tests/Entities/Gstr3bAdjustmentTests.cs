using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class Gstr3bAdjustmentTests
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid ActorId = Guid.NewGuid();

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.001)]
    [InlineData(10000000000000000)]
    public void Record_RejectsAmountsThatCannotBePosted(decimal igst)
    {
        var result = CreateSut(amounts: new(0, igst, 0, 0, 0));

        Assert.Equal("Gstr3b.AdjustmentAmountInvalid", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public void Record_RejectsNonAdjustableRowsAndIncompatibleBases()
    {
        var nonAdjustable = CreateSut(row: Gstr3bRowCode.R4C);
        var incompatible = CreateSut(basis: Gstr3bAdjustmentBasis.Section164);

        Assert.Equal("Gstr3b.AdjustmentRowNotAdjustable", Assert.Single(nonAdjustable.Errors).Code);
        Assert.Equal("Gstr3b.AdjustmentBasisNotAllowed", Assert.Single(incompatible.Errors).Code);
    }

    [Fact]
    public void Reversal_ReferencesOriginalAndSubtractsExactlyOnce()
    {
        var recorded = CreateSut();
        Assert.False(recorded.IsError);
        var original = recorded.Value;

        var result = original.CreateReversal(ActorId, RecordedAt.AddMinutes(1), "Entered twice");
        Assert.False(result.IsError);
        var reversal = result.Value;

        Assert.Equal(original.Id, reversal.ReversesAdjustmentId);
        Assert.Equal(original.Amounts, reversal.Amounts);
        Assert.Equal(default, original.EffectiveAmounts + reversal.EffectiveAmounts);
        Assert.Equal("Documented calculation", original.Reason);
        Assert.Equal("Gstr3b.AdjustmentIsReversal",
            Assert.Single(reversal.CreateReversal(ActorId, RecordedAt, "Retry").Errors).Code);
    }

    private static ErrorOr<Gstr3bAdjustment> CreateSut(
        Gstr3bRowCode row = Gstr3bRowCode.R4B1,
        Gstr3bAdjustmentBasis basis = Gstr3bAdjustmentBasis.Rule42,
        Gstr3bAmounts? amounts = null) =>
        Gstr3bAdjustment.Record(
            (Guid.NewGuid(), Guid.NewGuid()),
            (row, basis, amounts ?? new(0, 16.25m, 0, 0, 0)),
            " Documented calculation ",
            (ActorId, RecordedAt));
}
