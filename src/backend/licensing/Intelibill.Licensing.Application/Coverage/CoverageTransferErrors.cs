using ErrorOr;

namespace Intelibill.Licensing.Application.Coverage;

public static class CoverageTransferErrors
{
    public static Error Invalid => Error.Validation("Coverage.TransferInvalid",
        "Check the destination account, shop, remaining-access treatment, reason and acknowledgements.");
    public static Error NotFound => Error.NotFound("Coverage.TransferNotFound",
        "The coverage transfer request could not be found.");
    public static Error Changed => Error.Conflict("Coverage.TransferChanged",
        "The coverage, dates, permits or ownership changed. Review the latest details before confirming.");
    public static Error Conflict => Error.Conflict("Coverage.TransferConflict",
        "This shop already has an open coverage transfer request.");
    public static Error ConsentInvalid => Error.Conflict("Coverage.TransferConsentInvalid",
        "This consent cannot be recorded in its current state.");
    public static Error AuthorityChanged => Error.Conflict("Coverage.TransferAuthorityChanged",
        "Your billing ownership changed since this decision. Review the request and decide again.");
    public static Error PurposeDenied => Error.Forbidden("Coverage.TransferPurposeDenied",
        "Only the live owner named by this consent can decide it.");
    public static Error AuthorityUnavailable => Error.Failure("Coverage.TransferAuthorityUnavailable",
        "Shop authority could not be confirmed. Retry this decision.");
    // The merchant's signed receipt is answered with a bare status, so this code has no description of its own.
    public static Error ReceiptInvalid => Error.Validation("Coverage.TransferReceiptInvalid");
}
