using ErrorOr;
using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services;

public interface IHsnLookupService
{
    Task<ErrorOr<IReadOnlyList<HsnSuggestion>>> LookupAsync(string productName, CancellationToken cancellationToken = default);
}
