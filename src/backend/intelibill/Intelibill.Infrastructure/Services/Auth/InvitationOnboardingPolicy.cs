using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Auth;

internal sealed class InvitationOnboardingPolicy(IOptions<InvitationOnboardingOptions> options)
    : IInvitationOnboardingPolicy
{
    public bool ProvisionPendingUsersEnabled => options.Value.Enabled;
}
