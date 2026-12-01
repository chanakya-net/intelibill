namespace Intelibill.Application.Features.Users.Queries.GetInvitationOnboardingContext;

public sealed record GetInvitationOnboardingContextQuery(Guid InvitationId, string Token);

public sealed record InvitationOnboardingContextDto(string Action);

public static class InvitationOnboardingAction
{
    public const string SetPassword = "SetPassword";
    public const string SignIn = "SignIn";
}
