using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>An accepted order's billing document versions, newest first, before <paramref name="BeforeVersion"/> when set.</summary>
public sealed record ReadBillingDocumentsQuery(AdminSessionCaller Caller, Guid Account, Guid Order, int? BeforeVersion)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadBillingDocumentsQuery);
}
