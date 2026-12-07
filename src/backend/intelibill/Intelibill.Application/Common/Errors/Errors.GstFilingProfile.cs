using ErrorOr;
using DomainErrors = Intelibill.Domain.Common.Errors;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class GstFilingProfile
    {
        public static Error RegularRegimeRequired => DomainErrors.GstFilingProfile.RegularRegimeRequired;
        public static Error FrequencyRequired => DomainErrors.GstFilingProfile.FrequencyRequired;
        public static Error TurnoverBandRequired => DomainErrors.GstFilingProfile.TurnoverBandRequired;
        public static Error EffectiveFromNotMonthStart => DomainErrors.GstFilingProfile.EffectiveFromNotMonthStart;
        public static Error QuarterlyRequiresSmallTurnover => DomainErrors.GstFilingProfile.QuarterlyRequiresSmallTurnover;
        public static Error FrequencyChangeNotAtQuarterStart => DomainErrors.GstFilingProfile.FrequencyChangeNotAtQuarterStart;
        public static Error TurnoverBandChangeNotAtYearStart => DomainErrors.GstFilingProfile.TurnoverBandChangeNotAtYearStart;
        public static Error EffectiveFromBeforeRegistration => DomainErrors.GstFilingProfile.EffectiveFromBeforeRegistration;
        public static Error EffectiveFromTooFarAhead => DomainErrors.GstFilingProfile.EffectiveFromTooFarAhead;
        public static Error EffectiveFromBeforeGst => DomainErrors.GstFilingProfile.EffectiveFromBeforeGst;
        public static Error EffectiveFromCoversLockedReturn => DomainErrors.GstFilingProfile.EffectiveFromCoversLockedReturn;
        public static Error ReasonRequired => DomainErrors.GstFilingProfile.ReasonRequired;
        public static Error Unchanged => DomainErrors.GstFilingProfile.Unchanged;
        public static Error RevisionConflict => DomainErrors.GstFilingProfile.RevisionConflict;
        public static Error RegistrationDateInFuture => DomainErrors.GstFilingProfile.RegistrationDateInFuture;
        public static Error RegistrationDateInvalid => DomainErrors.GstFilingProfile.RegistrationDateInvalid;
        public static Error RegistrationDateNotApplicable => DomainErrors.GstFilingProfile.RegistrationDateNotApplicable;
    }
}
