using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Licensing;
using Intelibill.Api.Extensions;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Features.Auth.DTOs;
using Intelibill.Application.Features.Shops.Commands.CreateShop;
using Intelibill.Application.Features.Shops.Commands.DeclareShopTaxProfile;
using Intelibill.Application.Features.Shops.Commands.SetDefaultShop;
using Intelibill.Application.Features.Shops.Commands.SwitchActiveShop;
using Intelibill.Application.Features.Shops.Commands.UpdateShop;
using Intelibill.Application.Features.Shops.Commands.UpdateShopBankDetails;
using Intelibill.Application.Features.Shops.DTOs;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Application.Features.Shops.TillSettings;
using Intelibill.Application.Features.Shops.Queries.GetShopDetails;
using Intelibill.Application.Features.Shops.OfflineCutover;
using Intelibill.Application.Features.Shops.Queries.GetMyShops;
using Intelibill.Application.Features.Users.Commands.InviteShopMember;
using Intelibill.Application.Features.Users.Commands.RevokeShopInvitation;
using Intelibill.Application.Features.Users.Commands.UpdateShopMembership;
using Intelibill.Application.Features.Users.Queries.GetShopInvitations;
using Intelibill.Application.Features.Users.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/shops")]
[Authorize]
public sealed partial class ShopsController : AuthenticatedControllerBase
{
    public ShopsController(IMessageBus bus) : base(bus)
    {
    }

    [HttpGet("{shopId:guid}/setup")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetSetup(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopSetupStatusDto>>(
            new GetShopSetupQuery(shopId, UserId!.Value, ActiveShopId) { Session = SessionClaims.TryRead(User) }, cancellationToken);
        return result.ToActionResult(Ok);
    }

    [HttpGet("{shopId:guid}/setup/sample")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetSetupSample(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopSetupSampleDto>>(
            new GetShopSetupSampleQuery(shopId, UserId!.Value, ActiveShopId) { Session = SessionClaims.TryRead(User) }, cancellationToken);
        return result.ToActionResult(Ok);
    }

    [HttpGet("{shopId:guid}/setup/preferences")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetSetupPreferences(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopSetupPreferencesDto>>(
            new GetShopSetupPreferencesQuery(
                shopId,
                UserId!.Value,
                ActiveShopId)
            { Session = SessionClaims.TryRead(User) }, cancellationToken);
        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{shopId:guid}/setup/preferences")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> UpdateSetupPreferences(
        Guid shopId,
        [FromBody] UpdateShopSetupPreferencesRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopSetupPreferencesDto>>(
            new UpdateShopSetupPreferencesCommand(shopId, UserId!.Value, ActiveShopId,
                request.ExpectedVersion, request.ShowOnStartup, request.AcknowledgeSample)
            { Session = SessionClaims.TryRead(User) }, cancellationToken);
        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpGet("{shopId:guid}/till-settings")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetTillSettings(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopTillSettingsDto>>(
            new GetShopTillSettingsQuery(shopId, UserId!.Value, ActiveShopId), cancellationToken);
        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{shopId:guid}/till-settings")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public async Task<IActionResult> UpdateTillSettings(
        Guid shopId,
        [FromBody] UpdateShopTillSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopTillSettingsDto>>(
            new UpdateShopTillSettingsCommand(shopId, UserId!.Value, ActiveShopId, request.Enabled,
                request.ExpectedVersion, request.Reason, request.Confirmed)
            { Session = SessionClaims.TryRead(User) }, cancellationToken);
        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpGet("me")]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> GetMyShops(CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<IReadOnlyList<UserShopDto>>>(
            new GetMyShopsQuery(UserId!.Value),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("{shopId:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetShopDetails(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopDetailsDto>>(
            new GetShopDetailsQuery(UserId!.Value, shopId) { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public async Task<IActionResult> CreateShop([FromBody] CreateShopRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var session = CheckSession();
        if (session is not null)
        {
            return session;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<AccessScopeResult>>(
            new CreateShopCommand(
                UserId!.Value,
                SessionId!.Value,
                request.Name,
                request.Address,
                request.City,
                request.State,
                request.Pincode,
                request.ContactPerson,
                request.MobileNumber,
                request.GstNumber,
                request.TaxProfile?.ToInput())
            {
                Session = SessionClaims.TryRead(User),
                GstLookupId = request.GstLookupId
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    /// <summary>
    /// Declares the GST registration the shop issues documents under. Sales and offline ranges are
    /// refused until a profile is declared.
    /// </summary>
    [HttpPut("{shopId:guid}/tax-profile")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> DeclareTaxProfile(
        Guid shopId,
        [FromBody] DeclareShopTaxProfileRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopDetailsDto>>(
            new DeclareShopTaxProfileCommand(
                UserId!.Value,
                shopId,
                request.ToInput(),
                request.GstNumber,
                request.GstRegistrationDate)
            { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    /// <summary>
    /// Selects one of the caller's assigned shops. Membership, not ownership, controls selection:
    /// the handler checks the caller holds a live membership in the requested shop.
    /// </summary>
    [HttpPost("switch")]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> SwitchActiveShop([FromBody] SwitchActiveShopRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var session = CheckSession();
        if (session is not null)
        {
            return session;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<AccessScopeResult>>(
            new SwitchActiveShopCommand(UserId!.Value, SessionId!.Value, request.ShopId),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("default")]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> SetDefaultShop([FromBody] SetDefaultShopRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopPreferenceResult>>(
            new SetDefaultShopCommand(UserId!.Value, request.ShopId, ActiveShopId, SecurityVersion),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{shopId:guid}")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> UpdateShop(Guid shopId, [FromBody] UpdateShopRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopDetailsDto>>(
            new UpdateShopCommand(
                UserId!.Value,
                shopId,
                request.Name,
                request.Address,
                request.City,
                request.State,
                request.Pincode,
                request.ContactPerson,
                request.MobileNumber,
                request.GstNumber)
            { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    /// <summary>
    /// Changes one member's shop-scoped role and status. Ownership of the shop is re-read live
    /// inside the handler's authority lock, so the caller's <c>active_shop_role</c> claim is not
    /// what authorizes the change and the shop need not be the caller's active one.
    /// </summary>
    [HttpPatch("{shopId:guid}/members/{targetUserId:guid}")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public async Task<IActionResult> UpdateShopMembership(
        Guid shopId,
        Guid targetUserId,
        [FromBody] UpdateShopMembershipRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<MembershipDto>>(
            new UpdateShopMembershipCommand(
                UserId!.Value,
                shopId,
                targetUserId,
                request.Role,
                request.Status,
                request.ExpectedVersion)
            { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        if (!result.IsError && result.Value.IsSourceAuthorizedRemoval &&
            HttpContext.Features.Get<IHttpResponseBodyFeature>() is SuspensionResponseBodyFeature response)
        {
            response.ConfirmMemberRemoval();
        }

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    /// <summary>
    /// Invites one email address to this shop. The invitation grants nothing until the person who
    /// owns that verified address accepts it from their own account.
    /// </summary>
    // Sends mail to an address the caller chooses, so it shares the destination budget with every
    // other message an address can be sent.
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{shopId:guid}/invitations")]
    [RateLimit(Limit = 20, PeriodInMinutes = 60, BackoffMinutes = 15, Subject = RateLimitSubject.Destination, FailClosed = true)]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<IActionResult> InviteShopMember(
        Guid shopId,
        [FromBody] InviteShopMemberRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopInvitationDto>>(
            new InviteShopMemberCommand(UserId!.Value, shopId, request.Email, request.Role),
            cancellationToken);

        return result.ToActionResult(invitation => StatusCode(StatusCodes.Status201Created, invitation));
    }
#pragma warning restore CA1062

    [HttpGet("{shopId:guid}/invitations")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetShopInvitations(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<IReadOnlyList<ShopInvitationDto>>>(
            new GetShopInvitationsQuery(UserId!.Value, shopId),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    /// <summary>Withdraws a still-pending invitation, making its link unusable.</summary>
    [HttpDelete("{shopId:guid}/invitations/{invitationId:guid}")]
    [LicenceAction(LicenceAction.MemberRemoval)]
    public async Task<IActionResult> RevokeShopInvitation(Guid shopId, Guid invitationId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<bool>>(
            new RevokeShopInvitationCommand(UserId!.Value, shopId, invitationId),
            cancellationToken);

        return result.ToActionResult(_ => NoContent());
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{shopId:guid}/bank-details")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public async Task<IActionResult> UpdateShopBankDetails(
        Guid shopId,
        [FromBody] UpdateShopBankDetailsRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<ShopDetailsDto>>(
            new UpdateShopBankDetailsCommand(
                UserId!.Value,
                shopId,
                request.BankName,
                request.AccountNumber,
                request.AccountType,
                request.IfscCode,
                request.AccountHolderName)
            { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062
}
