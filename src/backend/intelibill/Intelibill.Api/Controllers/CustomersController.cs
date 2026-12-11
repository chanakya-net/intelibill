using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.ReadModels;
using Intelibill.Application.Features.Customers.Queries.GetCustomer;
using Intelibill.Application.Features.Customers.Queries.GetCustomerDirectory;
using Intelibill.Application.Features.Tills;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Features.Customers.Commands.AddCustomer;
using Intelibill.Application.Features.Customers.Commands.EditCustomer;
using Intelibill.Application.Features.Customers.Commands.RecordCustomerPayment;
using Intelibill.Application.Features.Customers.DTOs;
using Intelibill.Application.Features.Customers.Queries.GetCustomerAccount;
using Intelibill.Application.Features.Customers.Queries.GetCustomerCredit;
using Intelibill.Application.Features.Customers.Queries.GetCustomers;
using Intelibill.Application.Features.Payments.DTOs;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/customers")]
[Authorize]
public sealed class CustomersController : AuthenticatedControllerBase
{
    public CustomersController(IMessageBus bus) : base(bus)
    {
    }

    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetCustomers(CancellationToken cancellationToken)
    {
        var shop = CheckShop();
        if (shop is not null)
        {
            return shop;
        }

        var result = await Bus.InvokeAsync<ErrorOr<IReadOnlyList<CustomerDto>>>(
            new GetCustomersQuery(ActiveShopId!.Value),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("directory")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetDirectory([FromQuery] string? search, [FromQuery] string status = "all",
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerDirectoryDto>>(
            new GetCustomerDirectoryQuery(
                ActiveShopId!.Value,
                new PartyDirectoryQuery(search, status, pageNumber, pageSize)), cancellationToken);
        return result.ToActionResult(Ok);
    }

    [HttpGet("{customerId:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetById(Guid customerId, CancellationToken cancellationToken)
    {
        var auth = CheckShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerDto>>(
            new GetCustomerQuery(ActiveShopId!.Value, customerId), cancellationToken);
        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> AddCustomer([FromBody] AddCustomerRequest request, CancellationToken cancellationToken)
    {
        var shop = CheckShop();
        if (shop is not null)
        {
            return shop;
        }

        var session = SessionClaims.TryRead(User);
        if (session is null)
        {
            return Unauthorized();
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerDto>>(
            new AddCustomerCommand(
                session,
                request.Name,
                request.PhoneNumber,
                request.Address,
                request.IsActive,
                request.CreditLimit,
                request.CreditPolicyMode,
                request.Gstin,
                request.StateCode,
                request.CreditTermsDays,
                request.RegistrationType,
                request.Uin,
                request.GstLookupId,
                request.AlsoAddAsSupplier,
                request.SupplierCity,
                request.SupplierPin),
            cancellationToken);

        return result.ToActionResult(customer => CreatedAtAction(nameof(GetCustomers), customer));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{customerId:guid}")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<IActionResult> EditCustomer(
        Guid customerId,
        [FromBody] EditCustomerRequest request,
        CancellationToken cancellationToken)
    {
        var shop = CheckShop();
        if (shop is not null)
        {
            return shop;
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerDto>>(
            new EditCustomerCommand(
                ActiveShopId!.Value,
                customerId,
                request.Name,
                request.PhoneNumber,
                request.Address,
                request.IsActive,
                request.CreditLimit,
                request.CreditPolicyMode,
                SessionClaims.TryRead(User),
                request.Gstin,
                request.StateCode,
                request.CreditTermsDays,
                UserId,
                request.RegistrationType,
                request.Uin),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpGet("{customerId:guid}/account")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(
        AuditActions.ReportViewed,
        "CustomerAccount",
        EntityIdRouteKey = "customerId",
        ReportKind = "CustomerAccount")]
    public async Task<IActionResult> GetCustomerAccount(
        Guid customerId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerAccountDto>>(
            new GetCustomerAccountQuery(UserId!.Value, ActiveShopId!.Value, customerId, from, to),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    /// <summary>The checkout's credit preview for a customer: policy, limit, balance and what is available.</summary>
    [HttpGet("{customerId:guid}/credit")]
    [Authorize(Policy = "OwnerManagerOrStaff")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetCustomerCredit(Guid customerId, CancellationToken cancellationToken)
    {
        var shop = CheckShop();
        if (shop is not null)
        {
            return shop;
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerCreditStatusDto>>(
            new GetCustomerCreditQuery(ActiveShopId!.Value, customerId),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{customerId:guid}/payments")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.DueSettlement)]
    public async Task<IActionResult> RecordPayment(
        Guid customerId,
        [FromBody] RecordCustomerPaymentRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<CustomerLedgerEntryDto>>(
            new RecordCustomerPaymentCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                customerId,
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

/// <param name="CreditPolicyMode">Required; a request without one is refused as invalid.</param>
public sealed record AddCustomerRequest(
    string Name,
    string PhoneNumber,
    string? Address,
    bool IsActive,
    CreditPolicyMode CreditPolicyMode,
    decimal CreditLimit = 0m,
    string? Gstin = null,
    string? StateCode = null,
    int? CreditTermsDays = null,
    CustomerRegistrationType? RegistrationType = null,
    string? Uin = null,
    Guid? GstLookupId = null,
    bool AlsoAddAsSupplier = false,
    string? SupplierCity = null,
    string? SupplierPin = null);

/// <summary>Replaces the customer's details: an absent GSTIN, state or terms records none.</summary>
/// <param name="CreditPolicyMode">Required; a request without one is refused as invalid.</param>
public sealed record EditCustomerRequest(
    string Name,
    string PhoneNumber,
    string? Address,
    bool IsActive,
    decimal CreditLimit,
    CreditPolicyMode CreditPolicyMode,
    string? Gstin = null,
    string? StateCode = null,
    int? CreditTermsDays = null,
    CustomerRegistrationType? RegistrationType = null,
    string? Uin = null);

/// <param name="OperationKey">
/// Required durable identity of this payment. A retry with the same key replays the committed result.
/// </param>
public sealed record RecordCustomerPaymentRequest(
    decimal Amount,
    DateOnly PaymentDate,
    string? Notes,
    string? OperationKey,
    ReceiptTenderMethod? Method = null,
    Guid? BankAccountId = null,
    string? ExternalReference = null,
    IReadOnlyList<PaymentAllocationRequest>? Allocations = null, TillPostingContext? Till = null);
