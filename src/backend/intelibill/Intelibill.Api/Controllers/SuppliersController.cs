using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.ReadModels;
using Intelibill.Application.Features.Suppliers.Queries.GetSupplier;
using Intelibill.Application.Features.Suppliers.Queries.GetSupplierDirectory;
using Intelibill.Application.Features.Tills;
using Intelibill.Domain.Enums;
using Intelibill.Application.Features.Payments.DTOs;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Features.Suppliers.Commands.AddSupplier;
using Intelibill.Application.Features.Suppliers.Commands.DeleteSupplier;
using Intelibill.Application.Features.Suppliers.Commands.EditSupplier;
using Intelibill.Application.Features.SupplierLedger.Commands.MakeSupplierPayment;
using Intelibill.Application.Features.Suppliers.DTOs;
using Intelibill.Application.Features.Suppliers.Queries.GetSuppliers;
using Intelibill.Application.Features.SupplierLedger.DTOs;
using Intelibill.Application.Features.SupplierLedger.Queries.GetSupplierEntries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/suppliers")]
[Authorize]
public sealed class SuppliersController : AuthenticatedControllerBase
{
    public SuppliersController(IMessageBus bus) : base(bus)
    {
    }

    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetSuppliers(
        [FromQuery(Name = "include_system")] bool includeSystem = true,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<IReadOnlyList<SupplierDto>>>(
            new GetSuppliersQuery(UserId!.Value, ActiveShopId!.Value, includeSystem),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("{supplierId:guid}/ledger")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(
        AuditActions.ReportViewed,
        "SupplierLedger",
        EntityIdRouteKey = "supplierId",
        ReportKind = "SupplierLedger")]
    public async Task<IActionResult> GetSupplierLedger(Guid supplierId, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<IReadOnlyList<SupplierLedgerEntryDto>>>(
            new GetSupplierEntriesQuery(UserId!.Value, ActiveShopId!.Value, supplierId),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("directory")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetDirectory([FromQuery] string? search, [FromQuery] string status = "all",
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20, [FromQuery(Name = "include_system")] bool includeSystem = true,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<SupplierDirectoryDto>>(
            new GetSupplierDirectoryQuery(
                UserId!.Value,
                ActiveShopId!.Value,
                new PartyDirectoryQuery(search, status, pageNumber, pageSize),
                includeSystem), cancellationToken);
        return result.ToActionResult(Ok);
    }

    [HttpGet("{supplierId:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetById(Guid supplierId, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<SupplierDto>>(
            new GetSupplierQuery(UserId!.Value, ActiveShopId!.Value, supplierId), cancellationToken);
        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> AddSupplier([FromBody] AddSupplierRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var session = SessionClaims.TryRead(User);
        if (session is null)
        {
            return Unauthorized();
        }

        var result = await Bus.InvokeAsync<ErrorOr<SupplierDto>>(
            new AddSupplierCommand(
                session,
                request.Name,
                request.ContactPersonName,
                request.ContactPersonPhone,
                request.Address,
                request.City,
                request.StateCode,
                request.Pin,
                request.IsActive,
                request.IsPreferred,
                request.RegistrationType,
                request.Gstin,
                request.Pan,
                request.LegalName,
                request.GstLookupId,
                request.AlsoAddAsCustomer),
            cancellationToken);

        return result.ToActionResult(supplier => CreatedAtAction(nameof(GetSuppliers), supplier));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{supplierId:guid}")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<IActionResult> EditSupplier(
        Guid supplierId,
        [FromBody] EditSupplierRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var session = SessionClaims.TryRead(User);
        if (session is null)
        {
            return Unauthorized();
        }

        var result = await Bus.InvokeAsync<ErrorOr<SupplierDto>>(
            new EditSupplierCommand(
                session,
                supplierId,
                request.Name,
                request.ContactPersonName,
                request.ContactPersonPhone,
                request.Address,
                request.City,
                request.StateCode,
                request.Pin,
                request.IsActive,
                request.IsPreferred,
                request.RegistrationType,
                request.Gstin,
                request.Pan,
                request.LegalName),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpDelete("{supplierId:guid}")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> DeleteSupplier(Guid supplierId, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<Success>>(
            new DeleteSupplierCommand(UserId!.Value, ActiveShopId!.Value, supplierId, SessionClaims.TryRead(User)),
            cancellationToken);

        if (result.IsError)
        {
            return result.Errors.ToList().ToProblemResult();
        }

        return NoContent();
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{supplierId:guid}/payments")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.DueSettlement)]
    public async Task<IActionResult> MakePayment(
        Guid supplierId,
        [FromBody] MakePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<SupplierLedgerEntryDto>>(
            new MakeSupplierPaymentCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                supplierId,
                request.Amount,
                request.PaymentDate,
                request.Notes,
                request.OperationKey ?? string.Empty,
                request.Method,
                request.BankAccountId,
                request.ExternalReference,
                request.Allocations, request.Till),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062
}

public sealed record AddSupplierRequest(
    string Name,
    string? ContactPersonName,
    string? ContactPersonPhone,
    string Address,
    string City,
    string? StateCode,
    string Pin,
    bool IsActive,
    bool IsPreferred,
    SupplierRegistrationType RegistrationType = SupplierRegistrationType.Unregistered,
    string? Gstin = null,
    string? Pan = null,
    string? LegalName = null,
    Guid? GstLookupId = null,
    bool AlsoAddAsCustomer = false);

public sealed record EditSupplierRequest(
    string Name,
    string? ContactPersonName,
    string? ContactPersonPhone,
    string Address,
    string City,
    string? StateCode,
    string Pin,
    bool IsActive,
    bool IsPreferred,
    SupplierRegistrationType RegistrationType = SupplierRegistrationType.Unregistered,
    string? Gstin = null,
    string? Pan = null,
    string? LegalName = null);

/// <param name="OperationKey">
/// Required durable identity of this payment. A retry with the same key replays the committed result.
/// </param>
public sealed record MakePaymentRequest(
    decimal Amount,
    DateOnly PaymentDate,
    string? Notes,
    string? OperationKey,
    ReceiptTenderMethod? Method = null,
    Guid? BankAccountId = null,
    string? ExternalReference = null,
    IReadOnlyList<PaymentAllocationRequest>? Allocations = null, TillPostingContext? Till = null);
