using Intelibill.Api.Extensions;
using Intelibill.Api.Filters;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.OfflineCutover;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed partial class ShopsController
{
    [HttpGet("{shopId:guid}/tax-profile/offline-cutover")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<IActionResult> GetOfflineCutoverStatus(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<OfflineCutoverStatusDto>>(
            new GetOfflineCutoverStatusQuery(UserId!.Value, shopId) { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpPost("{shopId:guid}/tax-profile/offline-cutover")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> StartOfflineCutover(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<OfflineCutoverStatusDto>>(
            new StartOfflineCutoverCommand(UserId!.Value, shopId) { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpDelete("{shopId:guid}/tax-profile/offline-cutover")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> CancelOfflineCutover(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<OfflineCutoverStatusDto>>(
            new CancelOfflineCutoverCommand(UserId!.Value, shopId) { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
}
