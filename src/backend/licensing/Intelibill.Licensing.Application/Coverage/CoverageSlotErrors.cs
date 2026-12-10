using ErrorOr;

namespace Intelibill.Licensing.Application.Coverage;

public static class CoverageSlotErrors
{
    public static Error Invalid => Error.Validation("Coverage.SlotInvalid");
}
