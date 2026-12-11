using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>The account's refund request intake after a cursor, or one request when <paramref name="Request"/> is set.</summary>
public sealed record ListRefundIntakeQuery(AdminSessionCaller Caller, Guid Account, Guid? After, Guid? Request)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListRefundIntakeQuery);
}
