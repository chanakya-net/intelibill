using ErrorOr;

namespace Intelibill.Licensing.Application.Audit;

public static class AdminAuditErrors
{
    public static Error InvalidFilter => Error.Validation("Admin.AuditInvalidFilter", "Check the audit filters and page cursor.");
}
