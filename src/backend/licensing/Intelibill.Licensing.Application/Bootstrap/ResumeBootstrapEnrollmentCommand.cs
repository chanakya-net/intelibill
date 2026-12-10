namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>The pending first owner's email and password as submitted, from the request's origin.</summary>
public sealed record ResumeBootstrapEnrollmentCommand(string? Email, string? Password, string Origin)
{
    /// <summary>The password is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ResumeBootstrapEnrollmentCommand);
}
