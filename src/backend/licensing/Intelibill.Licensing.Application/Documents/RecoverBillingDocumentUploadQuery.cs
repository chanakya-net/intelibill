using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>The caller's own billing document version of an order, saved under <paramref name="OperationKey"/>.</summary>
public sealed record RecoverBillingDocumentUploadQuery(AdminSessionCaller Caller, Guid Account, Guid Order, Guid OperationKey)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverBillingDocumentUploadQuery);
}
