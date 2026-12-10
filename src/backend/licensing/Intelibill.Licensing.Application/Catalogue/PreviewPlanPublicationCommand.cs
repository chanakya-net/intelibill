using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>A preview of publishing a plan draft; <paramref name="Request"/> is null when the body was not readable JSON.</summary>
public sealed record PreviewPlanPublicationCommand(AdminSessionCaller Caller, Guid PlanId, Guid VersionId,
    PrepareCataloguePublication? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewPlanPublicationCommand);
}
