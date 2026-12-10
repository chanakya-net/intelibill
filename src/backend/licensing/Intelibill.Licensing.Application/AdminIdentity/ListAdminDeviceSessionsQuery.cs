namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// A page of the caller's own device sessions; <paramref name="PageSize"/> and <paramref name="Cursor"/> are the raw
/// query values, absent when not given.
/// </summary>
public sealed record ListAdminDeviceSessionsQuery(AdminSessionCaller Caller, string? PageSize, string? Cursor)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListAdminDeviceSessionsQuery);
}
