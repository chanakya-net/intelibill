using Microsoft.AspNetCore.Authorization;

namespace BarcodeAPI.Api.Authorization;

public class DualAuthHandler : AuthorizationHandler<DualAuthRequirement>
{
#pragma warning disable CA1062 // An early guard on context would change handler failure order.
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        DualAuthRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
#pragma warning restore CA1062
}
