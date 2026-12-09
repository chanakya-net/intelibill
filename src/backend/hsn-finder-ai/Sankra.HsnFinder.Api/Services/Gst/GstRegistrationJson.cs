using System.Text.Json;
using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services.Gst;

internal static class GstRegistrationJson
{
    public static GstRegistration ReadCommonFields(JsonElement record, string confirmedGstin, string provider) =>
        new()
        {
            Gstin = confirmedGstin,
            LegalName = record.Text("legal_name"),
            TradeName = record.Text("trade_name"),
            Pan = record.Text("pan") ?? confirmedGstin[2..12],
            Status = record.Text("status"),
            TaxpayerType = record.Text("taxpayer_type"),
            RegistrationDate = record.Text("registration_date"),
            CancellationDate = record.Text("cancellation_date"),
            NatureOfBusiness = ReadNatureOfBusiness(record.Property("nature_of_business")),
            Provider = provider,
            SourceDetails = record.Clone()
        };

    public static JsonElement Property(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    public static string? Text(this JsonElement element, string name)
    {
        var value = element.Property(name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static IReadOnlyList<string>? ReadNatureOfBusiness(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Array => value.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .ToArray(),
            _ => null
        };
}
