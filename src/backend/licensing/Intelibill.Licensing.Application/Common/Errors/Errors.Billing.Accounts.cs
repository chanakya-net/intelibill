using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static partial class Billing
    {
        public static Error AccountNameInvalid => Error.Validation(
            "Billing.AccountNameInvalid",
            $"Enter a billing account name of 1 to {MerchantBillingDelegationV1.MaximumAccountNameLength} characters.");

        public static Error OperationKeyInvalid => Error.Validation("Billing.OperationKeyInvalid", "The operation key is invalid.");

        public static Error OperationPayloadMismatch =>
            Error.Conflict("Billing.OperationPayloadMismatch", "This operation key was already used with different details.");

        public static Error OwnershipTransferInvalid =>
            Error.Validation("Billing.OwnershipTransferInvalid", "Review and confirm the transfer details.");

        public static Error OwnershipTransferMissing =>
            Error.NotFound("Billing.OwnershipTransferMissing", "This ownership transfer is unavailable.");

        public static Error OwnershipTransferConflict =>
            Error.Conflict("Billing.OwnershipTransferConflict", "The billing authority or transfer has changed.");

        public static Error InvitationRevisionConflict =>
            Error.Conflict("Billing.InvitationRevisionConflict", "Billing membership changed. Reload and try again.");

        public static Error InvitationUnavailable =>
            Error.NotFound("Billing.InvitationUnavailable", "This billing invitation is unavailable.");

        public static Error MemberRemovalInvalid =>
            Error.Validation("Billing.MemberRemovalInvalid", "Enter valid removal details and a reason.");

        public static Error MemberUnavailable => Error.NotFound("Billing.MemberUnavailable", "This billing member is unavailable.");

        public static Error MemberVersionConflict =>
            Error.Conflict("Billing.MemberVersionConflict", "Billing membership changed. Reload and try again.");

        public static Error OwnerRemovalForbidden =>
            Error.Conflict("Billing.OwnerRemovalForbidden", "The Billing Owner cannot be removed.");

        public static Error CancellationNotFound => Error.NotFound("Billing.CancellationNotFound", "Cancellation details are unavailable.");

        public static Error CancellationConflict =>
            Error.Conflict("Billing.CancellationConflict", "The term or affected shops changed. Review the current terms.");

        public static Error CancellationInvalid =>
            Error.Validation("Billing.CancellationInvalid", "Confirm the current term end and affected shops.");

        public static Error CancellationEffective =>
            Error.Conflict("Billing.CancellationEffective", "The cancellation has already taken effect and can no longer be withdrawn.");

        public static Error PlanVersionNotFound => Error.NotFound("Billing.PlanVersionNotFound", "The plan version was not found.");

        public static Error DelegationInvalid => Error.Unauthorized("Billing.DelegationInvalid", "The billing delegation is invalid.");

        public static Error DelegationReplayed =>
            Error.Unauthorized("Billing.DelegationReplayed", "The billing delegation has already been used.");

        public static Error AccountAccessDenied => Error.Forbidden("Billing.AccountAccessDenied", "Billing account access was denied.");

        public static Error MembershipUnavailable => Error.Failure("Billing.MembershipUnavailable", "Billing membership is unavailable.");

        public static Error DelegationUnavailable =>
            Error.Failure("Billing.DelegationUnavailable", "Billing access is temporarily unavailable.");

        public static Error AffiliationInvalid => Error.Validation("Billing.AffiliationInvalid", "Select a shop and one coverage choice.");

        public static Error AffiliationMissing => Error.NotFound("Billing.AffiliationMissing", "The affiliation request was not found.");

        public static Error AffiliationConflict =>
            Error.Conflict("Billing.AffiliationConflict", "The affiliation selection is no longer available.");
    }
}
