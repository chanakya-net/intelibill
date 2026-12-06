using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Policies;

/// <summary>
/// Pure GST return-period calendar, applicability, covering-return and carry-forward rules
/// across monthly and QRMP (quarterly with optional IFF) filing frequencies.
/// </summary>
public static class GstReturnPeriodRules
{
    private const int MaxCarryForwardMonths = 120;

    public sealed record ReturnPeriodSpec(
        GstReturnType ReturnType,
        GstPeriodKind PeriodKind,
        DateOnly PeriodStart,
        DateOnly PeriodEnd);

    /// <summary>First day of the Indian fiscal quarter (Apr, Jul, Oct or Jan) containing <paramref name="date"/>.</summary>
    public static DateOnly QuarterStartOf(DateOnly date)
    {
        var quarterStartMonth = date.Month switch
        {
            >= 4 and <= 6 => 4,
            >= 7 and <= 9 => 7,
            >= 10 and <= 12 => 10,
            _ => 1,
        };

        return new DateOnly(date.Year, quarterStartMonth, 1);
    }

    public static bool IsQuarterStart(DateOnly date) =>
        date.Day == 1 && date.Month is 1 or 4 or 7 or 10;

    /// <summary>True for months 1 and 2 of a fiscal quarter (eligible for QRMP IFF).</summary>
    public static bool IsIffEligibleMonth(DateOnly date) =>
        date.Month is 4 or 5 or 7 or 8 or 10 or 11 or 1 or 2;

    public static GstPeriodKind PeriodKindFor(GstReturnType returnType, GstFilingFrequency frequency) =>
        returnType == GstReturnType.Iff || frequency == GstFilingFrequency.Monthly
            ? GstPeriodKind.Month
            : GstPeriodKind.Quarter;

    public static DateOnly PeriodEndOf(GstPeriodKind kind, DateOnly periodStart) =>
        kind == GstPeriodKind.Quarter
            ? periodStart.AddMonths(3).AddDays(-1)
            : periodStart.AddMonths(1).AddDays(-1);

    /// <summary>Checks whether <paramref name="periodStart"/> is aligned and valid for the return type and frequency.</summary>
    public static bool IsApplicable(
        GstReturnType returnType,
        GstFilingFrequency frequency,
        DateOnly periodStart)
    {
        if (periodStart.Day != 1)
        {
            return false;
        }

        if (frequency == GstFilingFrequency.Monthly)
        {
            return returnType is GstReturnType.Gstr1 or GstReturnType.Gstr3b;
        }

        return returnType switch
        {
            GstReturnType.Gstr1 or GstReturnType.Gstr3b => IsQuarterStart(periodStart),
            GstReturnType.Iff => IsIffEligibleMonth(periodStart),
            _ => false,
        };
    }

    /// <summary>Returns the covering period bounds for <paramref name="date"/>, or null when the return does not apply.</summary>
    public static ReturnPeriodSpec? PeriodOf(
        GstReturnType returnType,
        GstFilingFrequency frequency,
        DateOnly date)
    {
        if (returnType == GstReturnType.Iff)
        {
            if (frequency != GstFilingFrequency.Quarterly || !IsIffEligibleMonth(date))
            {
                return null;
            }

            var monthStart = new DateOnly(date.Year, date.Month, 1);
            return new ReturnPeriodSpec(
                GstReturnType.Iff,
                GstPeriodKind.Month,
                monthStart,
                PeriodEndOf(GstPeriodKind.Month, monthStart));
        }

        if (returnType is not (GstReturnType.Gstr1 or GstReturnType.Gstr3b))
        {
            return null;
        }

        var kind = PeriodKindFor(returnType, frequency);
        var start = kind == GstPeriodKind.Quarter
            ? QuarterStartOf(date)
            : new DateOnly(date.Year, date.Month, 1);
        return new ReturnPeriodSpec(returnType, kind, start, PeriodEndOf(kind, start));
    }

    /// <summary>Calendar month starts covered by a period, strictly ascending.</summary>
    public static IReadOnlyList<DateOnly> CoveredMonths(GstPeriodKind kind, DateOnly periodStart) =>
        kind == GstPeriodKind.Quarter
            ? [periodStart, periodStart.AddMonths(1), periodStart.AddMonths(2)]
            : [periodStart];

    /// <summary>
    /// The outward return (GSTR-1 or filed IFF) that governs a document in <paramref name="monthStart"/>
    /// for <paramref name="scope"/> under <paramref name="frequency"/>.
    /// </summary>
    public static ReturnPeriodSpec CoveringReturn(
        GstFilingFrequency frequency,
        DateOnly monthStart,
        BuyerScope scope,
        Func<GstReturnType, DateOnly, bool> isFiled)
    {
        ArgumentNullException.ThrowIfNull(isFiled);

        var normalizedMonth = new DateOnly(monthStart.Year, monthStart.Month, 1);
        if (frequency == GstFilingFrequency.Monthly)
        {
            return new ReturnPeriodSpec(
                GstReturnType.Gstr1,
                GstPeriodKind.Month,
                normalizedMonth,
                PeriodEndOf(GstPeriodKind.Month, normalizedMonth));
        }

        if (scope == BuyerScope.Registered
            && IsIffEligibleMonth(normalizedMonth)
            && isFiled(GstReturnType.Iff, normalizedMonth))
        {
            return new ReturnPeriodSpec(
                GstReturnType.Iff,
                GstPeriodKind.Month,
                normalizedMonth,
                PeriodEndOf(GstPeriodKind.Month, normalizedMonth));
        }

        var quarterStart = QuarterStartOf(normalizedMonth);
        return new ReturnPeriodSpec(
            GstReturnType.Gstr1,
            GstPeriodKind.Quarter,
            quarterStart,
            PeriodEndOf(GstPeriodKind.Quarter, quarterStart));
    }

    /// <summary>The next calendar month after a filed return period ends.</summary>
    public static DateOnly NextMonthAfterFiled(GstPeriodKind periodKind, DateOnly periodStart) =>
        periodKind == GstPeriodKind.Quarter
            ? periodStart.AddMonths(3)
            : periodStart.AddMonths(1);

    /// <summary>
    /// Walks forward from <paramref name="documentMonth"/> until finding the first month whose
    /// covering outward return for <paramref name="scope"/> is not <see cref="GstReturnStatus.Filed"/>.
    /// A filed quarter jumps straight to the first month of the next quarter.
    /// </summary>
    public static GstReturnMonth ResolveReturnMonth(
        DateOnly documentMonth,
        BuyerScope scope,
        Func<DateOnly, GstFilingFrequency> frequencyOn,
        Func<GstReturnType, DateOnly, bool> isFiled)
    {
        ArgumentNullException.ThrowIfNull(frequencyOn);
        ArgumentNullException.ThrowIfNull(isFiled);

        var candidate = new DateOnly(documentMonth.Year, documentMonth.Month, 1);
        for (var step = 0; step < MaxCarryForwardMonths; step++)
        {
            var frequency = frequencyOn(candidate);
            var covering = CoveringReturn(frequency, candidate, scope, isFiled);
            if (!isFiled(covering.ReturnType, covering.PeriodStart))
            {
                return GstReturnMonth.Of(candidate);
            }

            candidate = NextMonthAfterFiled(covering.PeriodKind, covering.PeriodStart);
        }

        throw new InvalidOperationException(
            $"Unable to find an open GST return period within {MaxCarryForwardMonths} months of {documentMonth:yyyy-MM}.");
    }

    /// <summary>True when the outward return covering <paramref name="monthStart"/> for <paramref name="scope"/> is filed.</summary>
    public static bool IsCoveredByFiledOutwardReturn(
        GstFilingFrequency frequency,
        DateOnly monthStart,
        BuyerScope scope,
        Func<GstReturnType, DateOnly, bool> isFiled)
    {
        var covering = CoveringReturn(frequency, monthStart, scope, isFiled);
        return isFiled(covering.ReturnType, covering.PeriodStart);
    }

    /// <summary>Lists all applicable return period specifications across an Indian fiscal year (Apr..Mar).</summary>
    public static IReadOnlyList<ReturnPeriodSpec> BuildFiscalYearSchedule(
        int fiscalYearStart,
        Func<DateOnly, GstFilingFrequency> frequencyOn)
    {
        ArgumentNullException.ThrowIfNull(frequencyOn);

        var firstMonth = new DateOnly(fiscalYearStart, 4, 1);
        var specs = new List<ReturnPeriodSpec>(24);
        var seen = new HashSet<(GstReturnType Type, DateOnly Start)>();

        for (var offset = 0; offset < 12; offset++)
        {
            var monthStart = firstMonth.AddMonths(offset);
            var frequency = frequencyOn(monthStart);

            AddIfApplicable(specs, seen, GstReturnType.Gstr1, frequency, monthStart);
            AddIfApplicable(specs, seen, GstReturnType.Iff, frequency, monthStart);
            AddIfApplicable(specs, seen, GstReturnType.Gstr3b, frequency, monthStart);
        }

        return specs;
    }

    private static void AddIfApplicable(
        List<ReturnPeriodSpec> specs,
        HashSet<(GstReturnType Type, DateOnly Start)> seen,
        GstReturnType type,
        GstFilingFrequency frequency,
        DateOnly monthStart)
    {
        if (!IsApplicable(type, frequency, monthStart))
        {
            return;
        }

        if (!seen.Add((type, monthStart)))
        {
            return;
        }

        var kind = PeriodKindFor(type, frequency);
        specs.Add(new ReturnPeriodSpec(type, kind, monthStart, PeriodEndOf(kind, monthStart)));
    }
}
