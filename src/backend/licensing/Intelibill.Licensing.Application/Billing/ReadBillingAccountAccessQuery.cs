namespace Intelibill.Licensing.Application.Billing;

/// <summary>The actor's live access to the account the verified delegation <paramref name="Proof"/> names.</summary>
public sealed record ReadBillingAccountAccessQuery(VerifiedBillingDelegation Proof)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadBillingAccountAccessQuery);
}
