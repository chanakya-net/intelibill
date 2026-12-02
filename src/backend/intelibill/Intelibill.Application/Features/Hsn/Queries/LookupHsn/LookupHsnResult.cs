namespace Intelibill.Application.Features.Hsn.Queries.LookupHsn;

/// <summary>The HSN lookup answer sent to clients: every plausible classification, most likely first.</summary>
public sealed record LookupHsnResult(IReadOnlyList<HsnSuggestionResult> Suggestions);

/// <param name="HsnCode">4, 6 or 8 digits.</param>
/// <param name="GstRate">Total GST rate in percent, for example 18 or 0.25.</param>
public sealed record HsnSuggestionResult(string HsnCode, decimal GstRate);
