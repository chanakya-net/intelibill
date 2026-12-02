using ErrorOr;
using System.Text.Json.Serialization;

namespace Intelibill.Application.Common.Interfaces;

public interface IExternalHsnLookupService
{
    Task<ErrorOr<ApiResponse<IReadOnlyList<ExternalHsnSuggestion>>>> LookupAsync(
        string productName,
        CancellationToken cancellationToken);
}

public sealed record ApiResponse<T>(
    bool Success,
    T? Data,
    string? Error);

/// <summary>One pair as the HSN finder sends it: digits for the code, a number followed by "%" for the rate.</summary>
public sealed record ExternalHsnSuggestion(
    [property: JsonPropertyName("hsn_number")] string? HsnNumber,
    [property: JsonPropertyName("gst_rate")] string? GstRate);
