using ErrorOr;
using DomainErrors = Intelibill.Domain.Common.Errors;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class TallySettings
    {
        public static Error CompanyNameTooLong => DomainErrors.TallySettings.CompanyNameTooLong;
        public static Error CompanyNameInvalid => DomainErrors.TallySettings.CompanyNameInvalid;
        public static Error VersionConflict => DomainErrors.TallySettings.VersionConflict;
    }
}
