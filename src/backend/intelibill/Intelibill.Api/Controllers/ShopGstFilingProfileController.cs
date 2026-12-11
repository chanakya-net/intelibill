using System.Text.Json.Serialization;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/shops/{shopId:guid}/gst-filing-profile")]
[Authorize]
public sealed class ShopGstFilingProfileController(IMessageBus bus) : AuthenticatedControllerBase(bus)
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

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<GstFilingProfileDto>>(
            new GetGstFilingProfileQuery(shopId, UserId!.Value, ActiveShopId),
            cancellationToken);
        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> Declare(
        Guid shopId,
        [FromBody] DeclareGstFilingProfileRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<GstFilingProfileDto>>(
            new DeclareGstFilingProfileCommand(
                UserId!.Value,
                shopId,
                ActiveShopId,
                request.EffectiveFrom,
                request.FilingFrequency,
                request.TurnoverBand,
                request.RegistrationDate,
                request.ExpectedRevision,
                request.Reason)
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);
        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062
}

public sealed record DeclareGstFilingProfileRequest(
    DateOnly EffectiveFrom,
    GstFilingFrequency FilingFrequency,
    AggregateTurnoverBand TurnoverBand,
    DateOnly? RegistrationDate,
    [property: JsonRequired] int ExpectedRevision,
    string Reason);
