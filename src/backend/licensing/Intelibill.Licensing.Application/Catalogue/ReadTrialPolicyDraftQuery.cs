using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The open trial policy draft, for a Licensing Manager.</summary>
public sealed record ReadTrialPolicyDraftQuery(AdminSessionCaller Caller)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadTrialPolicyDraftQuery);
}
