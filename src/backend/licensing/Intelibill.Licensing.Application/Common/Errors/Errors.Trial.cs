using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Trial
    {
        public static Error PayloadMismatch =>
            Error.Conflict("Trial.PayloadMismatch", "This operation already has a different accepted payload.");
    }
}
