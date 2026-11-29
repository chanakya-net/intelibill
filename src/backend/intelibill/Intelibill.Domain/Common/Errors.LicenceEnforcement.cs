using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class LicenceEnforcement
    {
        public static Error AlreadyActivated => Error.Conflict("LicenceEnforcement.AlreadyActivated",
            "Licence enforcement is already active for this shop and its activation time cannot change.");
    }
}
