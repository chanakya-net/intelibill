using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class SupplierReturn
    {
        public static readonly Error CreditAlreadyAccepted = Error.Conflict(
            "SupplierReturn.CreditAlreadyAccepted", "Supplier credit has already been accepted.");

        public static readonly Error DebitNoteAlreadyIssued = Error.Conflict(
            "SupplierReturn.DebitNoteAlreadyIssued", "The purchase debit note has already been issued.");
    }
}
