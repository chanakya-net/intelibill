using ErrorOr;

namespace Intelibill.Licensing.Application.Subscriptions;

public static class SubscriptionCancellationErrors
{
    public static Error Missing => Error.NotFound("Billing.CancellationNotFound", "Cancellation details are unavailable.");

    public static Error Conflict => Error.Conflict("Billing.CancellationConflict",
        "The term or affected shops changed. Review the current terms.");

    public static Error Invalid => Error.Validation("Billing.CancellationInvalid", "Confirm the current term end and affected shops.");

    public static Error Effective => Error.Conflict("Billing.CancellationEffective",
        "The cancellation has already taken effect and can no longer be withdrawn.");
}
