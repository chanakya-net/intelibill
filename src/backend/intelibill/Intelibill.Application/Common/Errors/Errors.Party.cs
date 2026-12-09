using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class Party
    {
        public static Error InvalidType =>
            Error.Validation("Party.InvalidType", "Choose whether this GST lookup is for a customer or supplier.");

        public static Error CounterpartRegistrationUnsupported =>
            Error.Validation("Party.CounterpartRegistrationUnsupported", "This registration type cannot be used for both records.");
    }
}
