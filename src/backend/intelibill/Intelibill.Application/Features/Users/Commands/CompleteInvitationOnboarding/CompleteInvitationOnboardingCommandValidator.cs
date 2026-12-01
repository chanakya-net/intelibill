using FluentValidation;

namespace Intelibill.Application.Features.Users.Commands.CompleteInvitationOnboarding;

internal sealed class CompleteInvitationOnboardingCommandValidator
    : AbstractValidator<CompleteInvitationOnboardingCommand>
{
    public CompleteInvitationOnboardingCommandValidator()
    {
        RuleFor(x => x.InvitationId)
            .NotEmpty();

        RuleFor(x => x.Token)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(100);
    }
}
