using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Policies;

public sealed class GstReturnPeriodRulesTests
{
    [Theory]
    [InlineData(2026, 4, 15, 2026, 4, 1)]
    [InlineData(2026, 6, 30, 2026, 4, 1)]
    [InlineData(2026, 7, 1, 2026, 7, 1)]
    [InlineData(2026, 10, 31, 2026, 10, 1)]
    [InlineData(2027, 1, 1, 2027, 1, 1)]
    [InlineData(2027, 3, 31, 2027, 1, 1)]
    public void QuarterStartOf_FollowsIndianFiscalQuarters(int y, int m, int d, int qy, int qm, int qd)
    {
        var actual = GstReturnPeriodRules.QuarterStartOf(new DateOnly(y, m, d));
        Assert.Equal(new DateOnly(qy, qm, qd), actual);
    }

    [Fact]
    public void IsApplicable_MonthlyAllowsGstr1AndGstr3bEveryMonth_NeverIff()
    {
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(2026, month, 1);
            Assert.True(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr1, GstFilingFrequency.Monthly, start));
            Assert.True(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr3b, GstFilingFrequency.Monthly, start));
            Assert.False(GstReturnPeriodRules.IsApplicable(GstReturnType.Iff, GstFilingFrequency.Monthly, start));
        }

        Assert.False(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr1, GstFilingFrequency.Monthly, new DateOnly(2026, 10, 2)));
    }

    [Fact]
    public void IsApplicable_QrmpAllowsQuarterStartsForGstr1And3b_AndMonths1And2ForIff()
    {
        int[] quarterStarts = [1, 4, 7, 10];
        int[] iffMonths = [1, 2, 4, 5, 7, 8, 10, 11];
        int[] quarterEnds = [3, 6, 9, 12];

        foreach (var month in quarterStarts)
        {
            var start = new DateOnly(2026, month, 1);
            Assert.True(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr1, GstFilingFrequency.Quarterly, start));
            Assert.True(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr3b, GstFilingFrequency.Quarterly, start));
        }

        foreach (var month in iffMonths)
        {
            var start = new DateOnly(2026, month, 1);
            Assert.True(GstReturnPeriodRules.IsApplicable(GstReturnType.Iff, GstFilingFrequency.Quarterly, start));
        }

        foreach (var month in quarterEnds)
        {
            var start = new DateOnly(2026, month, 1);
            Assert.False(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr1, GstFilingFrequency.Quarterly, start));
            Assert.False(GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr3b, GstFilingFrequency.Quarterly, start));
            Assert.False(GstReturnPeriodRules.IsApplicable(GstReturnType.Iff, GstFilingFrequency.Quarterly, start));
        }
    }

    [Fact]
    public void CoveringReturn_QrmpUsesFiledIffForRegisteredOnly_AndQuarterGstr1Otherwise()
    {
        var oct = new DateOnly(2026, 10, 1);
        var nov = new DateOnly(2026, 11, 1);
        var dec = new DateOnly(2026, 12, 1);

        var octFiledIff = GstReturnPeriodRules.CoveringReturn(
            GstFilingFrequency.Quarterly,
            oct,
            BuyerScope.Registered,
            (type, start) => type == GstReturnType.Iff && start == oct);
        Assert.Equal(GstReturnType.Iff, octFiledIff.ReturnType);
        Assert.Equal(GstPeriodKind.Month, octFiledIff.PeriodKind);
        Assert.Equal(oct, octFiledIff.PeriodStart);

        var octUnfiledIff = GstReturnPeriodRules.CoveringReturn(
            GstFilingFrequency.Quarterly,
            oct,
            BuyerScope.Registered,
            (_, _) => false);
        Assert.Equal(GstReturnType.Gstr1, octUnfiledIff.ReturnType);
        Assert.Equal(GstPeriodKind.Quarter, octUnfiledIff.PeriodKind);
        Assert.Equal(oct, octUnfiledIff.PeriodStart);

        var octOther = GstReturnPeriodRules.CoveringReturn(
            GstFilingFrequency.Quarterly,
            oct,
            BuyerScope.Other,
            (type, start) => type == GstReturnType.Iff && start == oct);
        Assert.Equal(GstReturnType.Gstr1, octOther.ReturnType);
        Assert.Equal(GstPeriodKind.Quarter, octOther.PeriodKind);

        var decRegistered = GstReturnPeriodRules.CoveringReturn(
            GstFilingFrequency.Quarterly,
            dec,
            BuyerScope.Registered,
            (type, start) => type == GstReturnType.Iff && start == nov);
        Assert.Equal(GstReturnType.Gstr1, decRegistered.ReturnType);
        Assert.Equal(oct, decRegistered.PeriodStart);
    }

    [Fact]
    public void ResolveReturnMonth_MonthlyFiledCrossesFiscalYearBoundary()
    {
        var march = new DateOnly(2026, 3, 1);
        var resolved = GstReturnPeriodRules.ResolveReturnMonth(
            march,
            BuyerScope.Other,
            _ => GstFilingFrequency.Monthly,
            (type, start) => type == GstReturnType.Gstr1 && start == march);

        Assert.Equal(new GstReturnMonth(202604), resolved);
    }

    [Fact]
    public void ResolveReturnMonth_QrmpFiledIffMovesRegisteredOnly_AndFiledQuarterJumpsToNextQuarter()
    {
        var oct = new DateOnly(2026, 10, 1);
        var nov = new DateOnly(2026, 11, 1);

        var b2bAfterOctIff = GstReturnPeriodRules.ResolveReturnMonth(
            oct,
            BuyerScope.Registered,
            _ => GstFilingFrequency.Quarterly,
            (type, start) => type == GstReturnType.Iff && start == oct);
        Assert.Equal(new GstReturnMonth(202611), b2bAfterOctIff);

        var b2cAfterOctIff = GstReturnPeriodRules.ResolveReturnMonth(
            oct,
            BuyerScope.Other,
            _ => GstFilingFrequency.Quarterly,
            (type, start) => type == GstReturnType.Iff && start == oct);
        Assert.Equal(new GstReturnMonth(202610), b2cAfterOctIff);

        var b2bAfterOctAndNovIff = GstReturnPeriodRules.ResolveReturnMonth(
            oct,
            BuyerScope.Registered,
            _ => GstFilingFrequency.Quarterly,
            (type, start) => type == GstReturnType.Iff && (start == oct || start == nov));
        Assert.Equal(new GstReturnMonth(202612), b2bAfterOctAndNovIff);

        var anyAfterQ3Filed = GstReturnPeriodRules.ResolveReturnMonth(
            oct,
            BuyerScope.Other,
            _ => GstFilingFrequency.Quarterly,
            (type, start) => type == GstReturnType.Gstr1 && start == oct);
        Assert.Equal(new GstReturnMonth(202701), anyAfterQ3Filed);

        var anyAfterQ4Filed = GstReturnPeriodRules.ResolveReturnMonth(
            new DateOnly(2027, 2, 1),
            BuyerScope.Registered,
            _ => GstFilingFrequency.Quarterly,
            (type, start) => type == GstReturnType.Gstr1 && start == new DateOnly(2027, 1, 1));
        Assert.Equal(new GstReturnMonth(202704), anyAfterQ4Filed);
    }

    [Fact]
    public void BuildFiscalYearSchedule_MatchesMonthlyQrmpAndMidYearSwitch()
    {
        var monthly = GstReturnPeriodRules.BuildFiscalYearSchedule(2026, _ => GstFilingFrequency.Monthly);
        Assert.Equal(24, monthly.Count);
        Assert.DoesNotContain(monthly, p => p.ReturnType == GstReturnType.Iff);

        var qrmp = GstReturnPeriodRules.BuildFiscalYearSchedule(2026, _ => GstFilingFrequency.Quarterly);
        Assert.Equal(16, qrmp.Count);
        Assert.Equal(4, qrmp.Count(p => p.ReturnType == GstReturnType.Gstr1));
        Assert.Equal(4, qrmp.Count(p => p.ReturnType == GstReturnType.Gstr3b));
        Assert.Equal(8, qrmp.Count(p => p.ReturnType == GstReturnType.Iff));

        var switched = GstReturnPeriodRules.BuildFiscalYearSchedule(
            2026,
            d => d < new DateOnly(2026, 7, 1) ? GstFilingFrequency.Monthly : GstFilingFrequency.Quarterly);
        // Q1 monthly (6) + Q2..Q4 QRMP (3 quarters * 4 = 12) = 18
        Assert.Equal(18, switched.Count);
    }
}
