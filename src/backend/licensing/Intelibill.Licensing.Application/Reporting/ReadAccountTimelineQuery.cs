using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>A provider's page of one account's decision timeline, optionally for one shop.</summary>
public sealed record ReadAccountTimelineQuery(AdminSessionCaller Caller, Guid Account, Guid? Shop, int Limit, string? After)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadAccountTimelineQuery);
}
