namespace Intelibill.Application.Features.Users.Commands.CompleteInvitationOnboarding;

public sealed record CompleteInvitationOnboardingCommand(
    Guid InvitationId,
    string Token,
    string Password);
