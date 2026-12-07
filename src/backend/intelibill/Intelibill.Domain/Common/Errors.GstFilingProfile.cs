using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class GstFilingProfile
    {
        public static Error RegularRegimeRequired =>
            Error.Validation(
                "GstFilingProfile.RegularRegimeRequired",
                "Only a shop registered as a regular GST taxpayer declares a filing profile.");

        public static Error FrequencyRequired =>
            Error.Validation(
                "GstFilingProfile.FrequencyRequired",
                "Choose how often the shop files GSTR-1: monthly or quarterly (QRMP).");

        public static Error TurnoverBandRequired =>
            Error.Validation(
                "GstFilingProfile.TurnoverBandRequired",
                "Choose the shop's aggregate turnover band for the previous financial year.");

        public static Error EffectiveFromNotMonthStart =>
            Error.Validation(
                "GstFilingProfile.EffectiveFromNotMonthStart",
                "A filing profile starts on the first day of a month.");

        public static Error QuarterlyRequiresSmallTurnover =>
            Error.Validation(
                "GstFilingProfile.QuarterlyRequiresSmallTurnover",
                "Quarterly filing (QRMP) is only available up to ₹5 crore aggregate turnover.");

        public static Error FrequencyChangeNotAtQuarterStart =>
            Error.Validation(
                "GstFilingProfile.FrequencyChangeNotAtQuarterStart",
                "A change between monthly and quarterly filing starts on the first day of a quarter.");

        public static Error TurnoverBandChangeNotAtYearStart =>
            Error.Validation(
                "GstFilingProfile.TurnoverBandChangeNotAtYearStart",
                "A new turnover band starts on 1 April, the start of a financial year.");

        public static Error EffectiveFromBeforeRegistration =>
            Error.Validation(
                "GstFilingProfile.EffectiveFromBeforeRegistration",
                "A filing profile cannot start before the GST registration date.");

        public static Error EffectiveFromBeforeGst =>
            Error.Validation(
                "GstFilingProfile.EffectiveFromBeforeGst",
                "A filing profile cannot start before 1 July 2017.");

        public static Error EffectiveFromCoversLockedReturn =>
            Error.Conflict(
                "GstFilingProfile.EffectiveFromCoversLockedReturn",
                "A GST return for this period is already prepared or filed; start the filing profile after it.");

        public static Error EffectiveFromTooFarAhead =>
            Error.Validation(
                "GstFilingProfile.EffectiveFromTooFarAhead",
                "A filing profile can start at most twelve months ahead.");

        public static Error ReasonRequired =>
            Error.Validation(
                "GstFilingProfile.ReasonRequired",
                "Give a reason of up to 500 characters for this change.");

        public static Error Unchanged =>
            Error.Validation(
                "GstFilingProfile.Unchanged",
                "This profile is already in force from that month.");

        public static Error RevisionConflict =>
            Error.Conflict(
                "GstFilingProfile.RevisionConflict",
                "The filing profile changed since you opened it. Reload and try again.");

        public static Error RegistrationDateInFuture =>
            Error.Validation(
                "GstFilingProfile.RegistrationDateInFuture",
                "The GST registration date cannot be in the future.");

        public static Error RegistrationDateInvalid =>
            Error.Validation(
                "GstFilingProfile.RegistrationDateInvalid",
                "The GST registration date cannot be before 1 July 2017.");

        public static Error RegistrationDateNotApplicable =>
            Error.Validation(
                "GstFilingProfile.RegistrationDateNotApplicable",
                "A shop that is not registered under GST has no registration date.");
    }
}
