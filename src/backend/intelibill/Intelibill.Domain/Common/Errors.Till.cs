using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class Till
    {
        public static Error SettlementEvidenceInvalid =>
            Error.Validation(
                "Till.SettlementEvidenceInvalid",
                "Give one settlement disposition with a reason. A tender or drawer is allowed only when money moves.");

        public static Error TenderRequired =>
            Error.Validation("Till.TenderRequired", "A concrete known external tender is required.");
    }
}
