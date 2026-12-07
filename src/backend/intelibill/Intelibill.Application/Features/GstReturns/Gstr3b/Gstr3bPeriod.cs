using System.Globalization;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public readonly record struct Gstr3bPeriod(DateOnly Start, GstPeriodKind Kind)
{
    public bool IsValid =>
        Start.Day == 1 && Start.Year < 9999 && GstReturnMonth.Of(Start).IsValidGstPeriod
        && (Kind == GstPeriodKind.Month || Kind == GstPeriodKind.Quarter && GstReturnPeriodRules.QuarterStartOf(Start) == Start);

    public static bool TryParse(string? value, out Gstr3bPeriod period)
    {
        period = default;
        var text = value?.Trim();
        if (GstReturnMonth.TryParse(text, out var month))
        {
            period = new Gstr3bPeriod(month.FirstDay, GstPeriodKind.Month);
            return period.IsValid;
        }

        if (text is not { Length: 7 } || text[4] != '-' || text[5] != 'Q' || text[6] is < '1' or > '4'
            || !int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || year is < 2017 or >= 9999)
        {
            return false;
        }

        var firstMonth = (text[6] - '1') * 3 + 1;
        period = new Gstr3bPeriod(new DateOnly(year, firstMonth, 1), GstPeriodKind.Quarter);
        return period.IsValid;
    }

    public override string ToString() => Kind == GstPeriodKind.Quarter
        ? string.Create(CultureInfo.InvariantCulture, $"{Start.Year:0000}-Q{(Start.Month - 1) / 3 + 1}")
        : Start.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
