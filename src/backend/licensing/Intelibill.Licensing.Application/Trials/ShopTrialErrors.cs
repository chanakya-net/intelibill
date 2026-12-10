using ErrorOr;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>The refusals of a shop trial's signed consent delivery.</summary>
public static class ShopTrialErrors
{
    public static Error PayloadMismatch =>
        Error.Conflict("Trial.PayloadMismatch", "This operation already has a different accepted payload.");
}
