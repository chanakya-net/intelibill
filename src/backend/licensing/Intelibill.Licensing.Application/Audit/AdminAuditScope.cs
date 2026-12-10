namespace Intelibill.Licensing.Application.Audit;

/// <summary>What the provider identity audit read serves: its one scope and its largest page.</summary>
public static class AdminAuditScope
{
    public const string IdentityScope = "provider-identity";
    public const int MaxPageSize = 100;
}
