using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>A page of the published catalogue history after the version <paramref name="After"/>.</summary>
public sealed record ReadCatalogueHistoryQuery(AdminSessionCaller Caller, Guid? After)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCatalogueHistoryQuery);
}
