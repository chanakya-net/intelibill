using ErrorOr;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Sales.Services.CreditNotes;

/// <summary>
/// Statutory GST credit-note time limit under CGST Section 34(2): 30 November following the end of
/// the financial year in which the original invoice was issued (annual return date is not tracked).
/// </summary>
public static class CreditNoteTimeLimit
{
    public static DateOnly LastIssueDate(int invoiceFiscalYearStart) =>
        new(invoiceFiscalYearStart + 1, 11, 30);

    public static ErrorOr<Success> Check(DateOnly noteDate, int invoiceFiscalYearStart)
    {
        var lastDate = LastIssueDate(invoiceFiscalYearStart);
        return noteDate <= lastDate
            ? Result.Success
            : Errors.GstCreditNote.TimeLimitExpired(invoiceFiscalYearStart, lastDate);
    }
}
