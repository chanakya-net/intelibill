using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The confirmed publication of a previewed plan draft, with its one-time code.</summary>
public sealed record PublishPlanVersionCommand(AdminSessionCaller Caller, Guid PlanId, Guid VersionId, ConfirmCataloguePublication? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PublishPlanVersionCommand);
}
