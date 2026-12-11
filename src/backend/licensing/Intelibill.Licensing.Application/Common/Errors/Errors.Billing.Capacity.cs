using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static partial class Billing
    {
        public static Error CapacityReductionInvalid => Error.Validation(
            CapacityReductionsV1.Invalid,
            "Choose a smaller published package and an explicit non-empty set of retained shops.");

        public static Error CapacityReductionNotFound =>
            Error.NotFound(CapacityReductionsV1.NotFound, "The subscription term or scheduled reduction was not found.");

        public static Error CapacityReductionSourceChanged => Error.Conflict(
            CapacityReductionsV1.SourceChanged,
            "The subscription coverage or active counts changed. Review the current shops before confirming.");

        public static Error CapacityReductionExpired =>
            Error.Conflict(CapacityReductionsV1.Expired, "This reduction preview expired. Request a new preview.");

        public static Error CapacityReductionMemberConflict => Error.Conflict(
            CapacityReductionsV1.MemberConflict,
            "One or more retained shops exceed the target member allowance. Resolve active memberships first.");

        public static Error CapacityReductionAlreadyScheduled =>
            Error.Conflict(CapacityReductionsV1.AlreadyScheduled, "A capacity reduction is already scheduled for this subscription term.");

        public static Error CapacityReductionAlreadyFunded =>
            Error.Conflict(CapacityReductionsV1.AlreadyFunded, "This scheduled reduction is already funded and awaiting renewal.");

        public static Error CapacityReductionNeedsReview => Error.Conflict(
            CapacityReductionsV1.NeedsReview,
            "This subscription needs provider review before a reduction can be scheduled.");

        public static Error CapacityReductionUnavailable =>
            Error.Failure(CapacityReductionsV1.Unavailable, "Live shop membership counts are temporarily unavailable.");

        public static Error CapacityChangeInvalid => Error.Validation(
            CapacityChangeQuotesV1.Invalid,
            "Choose a published package that increases capacity without reducing the member allowance.");

        public static Error CapacityChangeNotFound =>
            Error.NotFound(CapacityChangeQuotesV1.NotFound, "The subscription term or quote was not found.");

        public static Error CapacityChangeSourceChanged => Error.Conflict(
            CapacityChangeQuotesV1.SourceChanged,
            "The subscription term changed. Review its current capacity and paid-through date.");

        public static Error CapacityChangeNeedsReview => Error.Conflict(
            CapacityChangeQuotesV1.NeedsReview,
            "This subscription's recorded evidence needs provider review before a change can be quoted.");
    }
}
