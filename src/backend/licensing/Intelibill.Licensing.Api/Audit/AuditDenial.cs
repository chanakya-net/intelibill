using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Api.Audit;

/// <summary>
/// Route metadata: a request that authorization forbids on the route writes an access-denied audit row with
/// <see cref="Action"/> (see <see cref="AdminAuditAccessDeniedHandler"/>). An attribute, so a controller action can
/// carry it as a Minimal API route does.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
internal sealed class AuditDenial(BootstrapAuditAction action) : Attribute
{
    public BootstrapAuditAction Action { get; } = action;

    /// <summary>The text of the record this replaced, which route listings print.</summary>
    public override string ToString() => $"AuditDenial {{ Action = {Action} }}";
}
