namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>The setup proof and the first owner's password as submitted, from the request's origin.</summary>
public sealed record ConsumeBootstrapProofCommand(string? ProofToken, string? Password, string Origin)
{
    /// <summary>The proof and password are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConsumeBootstrapProofCommand);
}
