using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static partial class Gstr2b
    {
        public static Error StatementSchemaInvalid(string position) => Error.Validation(
            "Gstr2b.StatementSchemaInvalid",
            "The GSTR-2B statement contains an invalid field or section.",
            new Dictionary<string, object> { ["position"] = position });

        public static Error RecipientGstinMismatch => Error.Validation(
            "Gstr2b.RecipientGstinMismatch",
            "The GSTR-2B recipient GSTIN must match the shop GSTIN.");

        public static Error StatementPeriodMismatch => Error.Validation(
            "Gstr2b.StatementPeriodMismatch",
            "The GSTR-2B statement month must match the selected month.");

        public static Error DocumentLimitExceeded => Error.Validation(
            "Gstr2b.DocumentLimitExceeded",
            "The GSTR-2B statement exceeds the maximum of 20,000 documents.");

        public static Error InvalidStatementDocuments(IReadOnlyList<int> positions) => Error.Validation(
            "Gstr2b.InvalidStatementDocuments",
            "The GSTR-2B statement contains documents with invalid registration, reference or amount details.",
            new Dictionary<string, object> { ["positions"] = positions });
    }
}
