using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.TallySettings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/shops/{shopId:guid}/tally-settings")]
[Authorize]
public sealed class ShopTallySettingsController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpGet]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Get(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopTallySettingsDto>>(
            new GetShopTallySettingsQuery(shopId, UserId!.Value, ActiveShopId),
            cancellationToken);
        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> Update(
        Guid shopId,
        [FromBody] UpdateShopTallySettingsRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopTallySettingsDto>>(
            new UpdateShopTallySettingsCommand(
                shopId,
                UserId!.Value,
                ActiveShopId,
                request.CompanyName,
                request.ExpectedVersion)
            {
                Session = SessionClaims.TryRead(User)
            },
            cancellationToken);
        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062
}

public sealed record UpdateShopTallySettingsRequest(string? CompanyName, int ExpectedVersion);
