using System.Text.Json.Serialization;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Features.Shops.Commands.DeclareShopTaxProfile;
using Intelibill.Domain.Enums;

namespace Intelibill.Api.Controllers;

public sealed record UpdateShopSetupPreferencesRequest(
    [property: JsonRequired] int ExpectedVersion,
    [property: JsonRequired] bool ShowOnStartup,
    bool AcknowledgeSample);

public sealed record CreateShopRequest(
    string Name,
    string Address,
    string City,
    string State,
    string Pincode,
    string? ContactPerson,
    string? MobileNumber,
    string? GstNumber,
    ShopTaxProfileRequest? TaxProfile = null)
{
    public Guid? GstLookupId { get; init; }
}

public sealed record ShopTaxProfileRequest(
    string? LegalName,
    string? StateCode,
    TaxRegime TaxRegime,
    string? InvoiceSeriesCode,
    EInvoiceStatus? EInvoiceStatus,
    string? CreditNoteSeriesCode = null)
{
    public ShopTaxProfileInput ToInput() =>
        new(LegalName, StateCode, TaxRegime, InvoiceSeriesCode, EInvoiceStatus, CreditNoteSeriesCode);
}

public sealed record DeclareShopTaxProfileRequest(
    string? LegalName,
    string? StateCode,
    TaxRegime TaxRegime,
    string? GstNumber,
    string? InvoiceSeriesCode,
    EInvoiceStatus? EInvoiceStatus,
    string? CreditNoteSeriesCode = null,
    DateOnly? GstRegistrationDate = null)
{
    public ShopTaxProfileInput ToInput() =>
        new(LegalName, StateCode, TaxRegime, InvoiceSeriesCode, EInvoiceStatus, CreditNoteSeriesCode);
}

public sealed record SwitchActiveShopRequest(Guid ShopId);

public sealed record UpdateShopMembershipRequest(
    string Role,
    string Status,
    long ExpectedVersion);

public sealed record InviteShopMemberRequest(string Email, string Role) : IRateLimitSubject
{
    string? IRateLimitSubject.Subject => Email;
}

public sealed record SetDefaultShopRequest(Guid ShopId);

public sealed record UpdateShopRequest(
    string Name,
    string Address,
    string City,
    string State,
    string Pincode,
    string? ContactPerson,
    string? MobileNumber,
    string? GstNumber);

public sealed record UpdateShopBankDetailsRequest(
    string? BankName,
    string? AccountNumber,
    string? AccountType,
    string? IfscCode,
    string? AccountHolderName);

public sealed record UpdateShopTillSettingsRequest(
    [property: JsonRequired] bool Enabled,
    [property: JsonRequired] int ExpectedVersion,
    string Reason,
    [property: JsonRequired] bool Confirmed);
