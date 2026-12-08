using Intelibill.Application.Common.Audit;
using Intelibill.Shared.Web.Logging;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Runtime field-name classifier backed by <see cref="LogEventRedactor"/> so audit payloads
/// never drift from the shared credential and personal-data rules.
/// </summary>
internal sealed class LogEventRedactorFieldClassifier : IAuditFieldClassifier
{
    public bool IsCredentialName(string? name) =>
        LogEventRedactor.IsCredentialName(name);

    public bool IsPersonalFieldName(string? name) =>
        LogEventRedactor.IsPersonalDataName(name)
        || AuditFieldRedaction.IsPersonalFieldName(name);
}
