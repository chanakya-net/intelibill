using Intelibill.Domain.Common;

namespace Intelibill.Domain.Entities;

public sealed class PasswordResetToken : BaseEntity
{
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public bool IsUsed { get; private set; }
    public long SecurityVersion { get; private set; } = -1;
    public string Destination { get; private set; } = string.Empty;

    public User User { get; private set; } = null!;

    public bool IsExpired => DateTimeOffset.UtcNow >= ExpiresAt;
    public bool IsValid => !IsUsed && !IsExpired;

    private PasswordResetToken() { }

#pragma warning disable CA1062 // An explicit null guard on destination would change exception behavior.
    public static PasswordResetToken Create(
        Guid userId,
        string tokenHash,
        int expiryMinutes = 15,
        long securityVersion = -1,
        string destination = "")
    {
        return new PasswordResetToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            SecurityVersion = securityVersion,
            Destination = destination.Trim().ToLowerInvariant(),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(expiryMinutes),
        };
    }
#pragma warning restore CA1062

    public void MarkAsUsed()
    {
        IsUsed = true;
    }
}
