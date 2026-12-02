using System.Text.Json.Serialization;

namespace HsnFinder.Api.Models.Responses;

public sealed record HsnSuggestion(
    [property: JsonPropertyName("hsn_number")] string HsnNumber,
    [property: JsonPropertyName("gst_rate")] string GstRate);
