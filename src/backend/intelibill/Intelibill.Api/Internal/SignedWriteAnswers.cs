using ErrorOr;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Api.Internal;

/// <summary>The answer licensing reads from a signed write command: applied, refused, in conflict or worth retrying.</summary>
internal static class SignedWriteAnswers
{
    internal static IResult From(ErrorOr<Success> result) => !result.IsError
        ? Results.NoContent()
        : result.FirstError.Type switch
        {
            ErrorType.Unauthorized => Results.Unauthorized(),
            ErrorType.Conflict when result.FirstError.Code != LicenceErrors.BusyCode => Results.Conflict(),
            _ => Results.StatusCode(503),
        };
}
