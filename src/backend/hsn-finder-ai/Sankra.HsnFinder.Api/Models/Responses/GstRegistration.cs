using System.Text.Json;

namespace HsnFinder.Api.Models.Responses;

public sealed record GstRegistration
{
    public required string Gstin { get; init; }
    public string? LegalName { get; init; }
    public string? TradeName { get; init; }
    public string? Pan { get; init; }
    public string? Status { get; init; }
    public string? TaxpayerType { get; init; }
    public string? Constitution { get; init; }
    public string? RegistrationDate { get; init; }
    public string? CancellationDate { get; init; }
    public string? StateJurisdiction { get; init; }
    public string? CentreJurisdiction { get; init; }
    public IReadOnlyList<string>? NatureOfBusiness { get; init; }
    public bool? EInvoiceEnabled { get; init; }
    public GstAddress? Address { get; init; }
    public bool IsTestData { get; init; }
    public required string Provider { get; init; }
    public required JsonElement SourceDetails { get; init; }
}

public sealed record GstAddress(
    string? Full,
    string? City,
    string? District,
    string? State,
    string StateCode,
    string? Pincode);
