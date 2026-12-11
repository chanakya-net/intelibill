using Intelibill.Domain.Common;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class User : BaseEntity
{
    private const string DefaultLanguage = "en-IN";
    private static readonly HashSet<string> SupportedLanguages =
    [
        "en-IN",
        "hi-IN",
        "ta-IN",
        "te-IN",
        "bn-IN",
        "ml-IN",
    ];

    public string? Email { get; private set; }
    /// <summary>
    /// Normalized invitation destination held by a disabled placeholder account until the
    /// recipient sets their first password. Kept distinct from <see cref="Email"/> so ordinary
    /// signup and verified email change remain free to claim the sign-in namespace first.
    /// </summary>
    public string? PendingInvitationEmail { get; private set; }
    public string? PhoneNumber { get; private set; }
    public string? PasswordHash { get; private set; }
    public string FirstName { get; private set; } = string.Empty;
    public string LastName { get; private set; } = string.Empty;
    public string Language { get; private set; } = DefaultLanguage;
    /// <summary>
    /// Business history: true once the account has held any shop membership, and never false again,
    /// even after every membership is removed. Only <see cref="AddShopMembership"/> sets it. Such an
    /// account cannot be recovered by proving a recycled phone number or a re-registered address.
    /// </summary>
    public bool RequiresOperatorRecovery { get; private set; }
    public long SecurityVersion { get; private set; }
    public bool IsEmailVerified { get; private set; }

    /// <summary>
    /// True only after the holder proved a code sent to <see cref="PhoneNumber"/>. While this is
    /// false the number is contact information, never a credential.
    /// </summary>
    public bool IsPhoneVerified { get; private set; }

    public DateTimeOffset? PhoneVerifiedAt { get; private set; }

    public bool IsLoginEnabled { get; private set; } = true;

    public bool IsPendingInvitation => PendingInvitationEmail is not null;

    private readonly List<ShopMembership> _shopMemberships = [];
    public IReadOnlyList<ShopMembership> ShopMemberships => _shopMemberships.AsReadOnly();

    private User() { }

#pragma warning disable CA1062 // An explicit null guard on email would change exception behavior.
    public static User CreateWithEmail(
        string email,
        string passwordHash,
        string firstName,
        string lastName,
        string? phoneNumber = null)
    {
        var user = new User
        {
            Email = email.Trim().ToLowerInvariant(),
            PasswordHash = passwordHash,
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim(),
        };
        user.AddDomainEvent(new UserRegisteredEvent(user.Id, user.Email));
        return user;
    }
#pragma warning restore CA1062

    public static User CreateWithPhone(string phoneNumber, string firstName, string lastName)
    {
        var user = new User
        {
            PhoneNumber = phoneNumber,
            FirstName = firstName,
            LastName = lastName,
        };
        user.AddDomainEvent(new UserRegisteredEvent(user.Id, null));
        return user;
    }

    /// <summary>
    /// Provisions a disabled, credential-free placeholder for an invited email address that has no
    /// account yet. Emits no registration event until <see cref="ActivateFromInvitation"/> runs.
    /// </summary>
    public static User CreatePendingForInvitation(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return new User
        {
            PendingInvitationEmail = email.Trim().ToLowerInvariant(),
            Email = null,
            IsEmailVerified = false,
            PhoneNumber = null,
            IsPhoneVerified = false,
            PasswordHash = null,
            FirstName = string.Empty,
            LastName = string.Empty,
            IsLoginEnabled = false,
            RequiresOperatorRecovery = false,
        };
    }

    /// <summary>
    /// Explicit transition from an invite placeholder to a live verified email-and-password account.
    /// </summary>
    public void ActivateFromInvitation(string email, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        var normalized = email.Trim().ToLowerInvariant();
        if (!IsPendingInvitation
            || IsLoginEnabled
            || Email is not null
            || PasswordHash is not null
            || !string.Equals(PendingInvitationEmail, normalized, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only a matching pending invitation user can be activated.");
        }

        Email = normalized;
        PendingInvitationEmail = null;
        IsEmailVerified = true;
        PasswordHash = passwordHash;
        IsLoginEnabled = true;
        SecurityVersion++;
        AddDomainEvent(new UserRegisteredEvent(Id, Email));
    }

#pragma warning disable CA1062 // An explicit null guard on email would change exception behavior.
    public void VerifyEmail(string email)
    {
        EnsureNotPendingInvitation();
        Email = email.Trim().ToLowerInvariant();
        IsEmailVerified = true;
        SecurityVersion++;
    }
#pragma warning restore CA1062
#pragma warning disable CA1062 // An explicit null guard on phoneNumber would change exception behavior.
    /// <summary>
    /// Binds a proved number as a sign-in factor. Gaining a factor is a security transition, so
    /// every existing session is invalidated: whoever was signed in before did not hold this proof.
    /// </summary>
    public void VerifyPhone(string phoneNumber, DateTimeOffset verifiedAt)
    {
        EnsureNotPendingInvitation();
        PhoneNumber = phoneNumber.Trim();
        IsPhoneVerified = true;
        PhoneVerifiedAt = verifiedAt;
        SecurityVersion++;
    }
#pragma warning restore CA1062

    /// <summary>
    /// Drops the number and the proof together. Clearing one without the other would leave the
    /// account claiming a verified factor for a number it no longer holds.
    /// </summary>
    public void ClearVerifiedPhone()
    {
        var hadVerifiedPhone = IsPhoneVerified;
        PhoneNumber = null;
        IsPhoneVerified = false;
        PhoneVerifiedAt = null;
        if (hadVerifiedPhone)
        {
            SecurityVersion++;
        }
    }

    public void InvalidateSessions() => SecurityVersion++;

#pragma warning disable CA1062 // An explicit null guard on membership would change exception behavior.
    /// <summary>Every new membership is added through here, so it also records business history.</summary>
    public void AddShopMembership(ShopMembership membership)
    {
        EnsureNotPendingInvitation();
        RequiresOperatorRecovery = true;
        membership.AttachUser(this);
        _shopMemberships.Add(membership);
    }
#pragma warning restore CA1062

    public void UpdatePassword(string passwordHash)
    {
        EnsureNotPendingInvitation();
        PasswordHash = passwordHash;
        SecurityVersion++;
    }

    public void SetLoginEnabled(bool isLoginEnabled)
    {
        EnsureNotPendingInvitation();
        if (IsLoginEnabled != isLoginEnabled)
        {
            SecurityVersion++;
        }

        IsLoginEnabled = isLoginEnabled;
    }

#pragma warning disable CA1062 // An explicit null guard on firstName and lastName would change exception behavior.
#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    public void UpdateProfile(string email, string? phoneNumber, string firstName, string lastName, string? language)
    {
        EnsureNotPendingInvitation();
        // A verified number is a credential, and editing a profile is not proof of holding it.
        // Changing one goes through the phone-change flow, which proves the new number first.
        if (!IsPhoneVerified)
        {
            PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();
        }

        FirstName = firstName.Trim();
        LastName = lastName.Trim();
        SetLanguage(language);
    }
#pragma warning restore IDE0060
#pragma warning restore CA1062

    private void EnsureNotPendingInvitation()
    {
        if (IsPendingInvitation)
        {
            throw new InvalidOperationException("A pending invitation placeholder must be activated first.");
        }
    }

    public void SetLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            Language = DefaultLanguage;
            return;
        }

        var normalizedLanguage = language.Trim();
        Language = SupportedLanguages.Contains(normalizedLanguage)
            ? normalizedLanguage
            : DefaultLanguage;
    }
}
