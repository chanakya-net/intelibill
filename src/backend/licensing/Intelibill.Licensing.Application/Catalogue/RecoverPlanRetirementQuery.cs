using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The caller's own retirement recorded under <paramref name="OperationKey"/>.</summary>
public sealed record RecoverPlanRetirementQuery(AdminSessionCaller Caller, Guid OperationKey)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverPlanRetirementQuery);
}
