using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Reporting
    {
        public static Error InvalidAccessAttentionFilter => Error.Validation(
            "Reporting.InvalidAccessAttentionFilter",
            "Choose a supported access attention filter, valid identifiers and bounded duration windows.");

        public static Error AccessDenied => Error.Forbidden(
            "Reporting.AccessDenied",
            "Only Support, Billing, Licensing Manager or Security administrators can read access reporting.");

        public static Error NotFound => Error.NotFound("Reporting.NotFound", "No access reporting exists for that account or shop.");

        public static Error InvalidPage =>
            Error.Validation("Reporting.InvalidPage", "Choose a page size from 1 to 100 and a valid cursor.");

        public static Error Restart =>
            Error.Conflict("Reporting.Restart", "The visible history changed since the first page. Start again from the first page.");

        public static Error FinanceDenied =>
            Error.Forbidden("Reporting.FinanceDenied", "Only Billing administrators can read the money report.");

        public static Error InvalidFilter => Error.Validation(
            "Reporting.InvalidFilter",
            "Choose an offset-qualified from and to (from before to, at most 366 days), a supported currency and a valid account.");

        public static Error InvalidAttentionFilter =>
            Error.Validation("Reporting.InvalidAttentionFilter", "Choose a supported finance attention category and a valid account.");
    }
}
