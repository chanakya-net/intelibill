using System.ComponentModel.DataAnnotations;

namespace HsnFinder.Api.Models.Requests;

public sealed record HsnLookupRequest(
    [param: Required, MaxLength(HsnLookupRequest.MaxProductNameLength)] string ProductName)
{
    public const int MaxProductNameLength = 500;
}
