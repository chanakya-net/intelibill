using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The caller's own publication prepared under <paramref name="OperationKey"/>.</summary>
public sealed record RecoverCataloguePublicationQuery(AdminSessionCaller Caller, Guid OperationKey)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCataloguePublicationQuery);
}
