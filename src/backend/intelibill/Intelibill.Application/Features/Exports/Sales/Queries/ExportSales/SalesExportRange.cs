using ErrorOr;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;

public static class SalesExportRange
{
    private const int MaxDays = 366;

    /// <summary>The catalogue error refusing the range, or null when it is allowed.</summary>
    public static Error? Validate(DateOnly start, DateOnly end)
    {
        if (start > end)
        {
            return Errors.Export.InvalidDateRange;
        }

        return end.DayNumber - start.DayNumber > MaxDays
            ? Errors.Export.DateRangeTooLong
            : null;
    }
}
