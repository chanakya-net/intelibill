using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Capacity
    {
        // The merchant's signed events are answered with a bare status, so this code has no description of their own.
        public static Error InvalidReceipt => Error.Validation("Capacity.InvalidReceipt");
    }
}
