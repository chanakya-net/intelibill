namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A provider sign-in attempt as submitted: email, password and authenticator code, each possibly absent.</summary>
public sealed record SignInAdminCommand(string? Email, string? Password, string? Otp)
{
    /// <summary>The password and code are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(SignInAdminCommand);
}
