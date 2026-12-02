using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services;

public sealed record HsnReplyParseResult(
    IReadOnlyList<HsnSuggestion> Suggestions,
    int DroppedItems,
    string? FailureReason)
{
    // An answer that could not be read, or whose every item was invalid, says nothing about the product,
    // so it must not be remembered as "no match".
    public bool IsCacheable => FailureReason is null && (Suggestions.Count > 0 || DroppedItems == 0);

    public static HsnReplyParseResult Failed(string reason) => new([], 0, reason);
}
