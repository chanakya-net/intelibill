using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Exports.Tally;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/shops/{shopId:guid}/tally-profile")]
[Authorize]
public sealed class TallyProfileController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpGet]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Get(Guid shopId, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }
        var result = await Bus.InvokeAsync<ErrorOr<TallyProfileDto>>(
            new GetTallyProfileQuery(shopId, UserId!.Value, ActiveShopId), ct);
        return result.ToActionResult(Ok);
    }

    [HttpPut]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> Update(Guid shopId, [FromBody] TallyProfileUpdate request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }
        var result = await Bus.InvokeAsync<ErrorOr<TallyProfileDto>>(
            new UpdateTallyProfileCommand(shopId, UserId!.Value, SessionClaims.TryRead(User), request), ct);
        return result.ToActionResult(Ok);
    }

    [HttpPut("ledger-mappings")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> SetMappings(Guid shopId, [FromBody] TallyLedgerMappingsUpdate request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }
        var result = await Bus.InvokeAsync<ErrorOr<TallyProfileDto>>(
            new SetTallyLedgerMappingsCommand(shopId, UserId!.Value, SessionClaims.TryRead(User), request), ct);
        return result.ToActionResult(Ok);
    }
}
