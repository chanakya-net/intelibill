using System.Globalization;

namespace Intelibill.Domain.ValueObjects;

/// <summary>A calendar month a GST ledger line is reported in, stored as <c>yyyymm</c> (for example <c>202611</c>).</summary>
public readonly record struct GstReturnMonth(int Value) : IComparable<GstReturnMonth>
{
    public const int MinimumValue = 201707;

    public static GstReturnMonth Of(DateOnly businessDate) =>
        new(businessDate.Year * 100 + businessDate.Month);

    public int Year => Value / 100;

    public int Month => Value % 100;

    /// <summary>GSTR-1 portal filing period format (<c>MMYYYY</c>).</summary>
    public string PortalPeriod =>
        string.Create(CultureInfo.InvariantCulture, $"{Month:00}{Year:0000}");

    public DateOnly FirstDay => new(Year, Month, 1);

    public DateOnly LastDay => new(Year, Month, DateTime.DaysInMonth(Year, Month));

    public bool IsValidGstPeriod => Month is >= 1 and <= 12 && Value >= MinimumValue;

    public static bool TryParse(string? value, out GstReturnMonth month)
    {
        month = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != 7 || trimmed[4] != '-')
        {
            return false;
        }

        if (!DateOnly.TryParseExact(
            $"{trimmed}-01",
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date))
        {
            return false;
        }

        month = Of(date);
        return true;
    }

    public int MonthsUntilInclusive(GstReturnMonth end) =>
        ((end.Year - Year) * 12) + (end.Month - Month) + 1;

    public int CompareTo(GstReturnMonth other) => Value.CompareTo(other.Value);

    public static bool operator <(GstReturnMonth left, GstReturnMonth right) => left.Value < right.Value;

    public static bool operator <=(GstReturnMonth left, GstReturnMonth right) => left.Value <= right.Value;

    public static bool operator >(GstReturnMonth left, GstReturnMonth right) => left.Value > right.Value;

    public static bool operator >=(GstReturnMonth left, GstReturnMonth right) => left.Value >= right.Value;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Year:0000}-{Month:00}");
}
