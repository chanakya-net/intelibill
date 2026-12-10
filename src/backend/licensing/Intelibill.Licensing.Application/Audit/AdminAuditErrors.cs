using ErrorOr;

namespace Intelibill.Licensing.Application.Audit;

public static class AdminAuditErrors
{
    /// <summary>The audit read names a scope other than the provider identity audit.</summary>
    public static Error ScopeUnavailable => Error.Forbidden("Admin.AccessDenied", "Provider access is unavailable.");

    public static Error InvalidFilter => Error.Validation("Admin.AuditInvalidFilter", "Check the audit filters and page cursor.");
}
