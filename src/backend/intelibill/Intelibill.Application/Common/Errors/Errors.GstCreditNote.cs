using System.Globalization;
using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class GstCreditNote
    {
        public static Error TimeLimitExpired(int invoiceFiscalYearStart, DateOnly lastIssueDate)
        {
            var fiscalYearLabel = string.Create(
                CultureInfo.InvariantCulture,
                $"{invoiceFiscalYearStart}-{(invoiceFiscalYearStart + 1) % 100:00}");
            var formattedDate = lastIssueDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

            return Error.Conflict(
                "GstCreditNote.TimeLimitExpired",
                $"A GST credit note for an invoice of fiscal year {fiscalYearLabel} could be issued only until "
                + $"{formattedDate}. This return cannot reverse GST.",
                new Dictionary<string, object>
                {
                    ["lastIssueDate"] = lastIssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["invoiceFiscalYear"] = fiscalYearLabel,
                });
        }

        public const string OriginalPeriodClosedCode = "GstCreditNote.OriginalPeriodClosed";

        public static Error OriginalPeriodClosed(DateOnly monthStart) =>
            Error.Conflict(
                OriginalPeriodClosedCode,
                $"The credit note belongs to {monthStart.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}, "
                + "which is closed. Ask an owner to reopen it before voiding this return.");

        public static Error NotFound =>
            Error.NotFound("GstCreditNote.NotFound", "This return has no GST credit note.");
    }
}
