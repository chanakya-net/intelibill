namespace Intelibill.Application.Common.Interfaces;

/// <summary>
/// Controls whether newly issued invitations provision pending placeholder users and enable the
/// first-password onboarding flow. Allows staged rollout (migration → API → web → enable).
/// </summary>
public interface IInvitationOnboardingPolicy
{
    bool ProvisionPendingUsersEnabled { get; }
}
