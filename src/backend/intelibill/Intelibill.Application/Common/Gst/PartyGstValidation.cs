using ErrorOr;
using FluentValidation;
using FluentValidation.Results;

namespace Intelibill.Application.Common.Gst;

internal static class PartyGstValidation
{
    internal static void AddFailures<T>(ValidationContext<T> context, IReadOnlyList<Error> errors)
    {
        foreach (var error in errors)
        {
            context.AddFailure(new ValidationFailure(Property(error.Code), error.Description) { ErrorCode = error.Code });
        }
    }

    private static string Property(string code) => code[(code.IndexOf('.') + 1)..] switch
    {
        "StateRequired" or "StateCodeInvalid" or "OverseasStateInvalid" or "GstinStateMismatch" => "StateCode",
        "RegistrationTypeInvalid" => "RegistrationType",
        "PanInvalid" or "PanGstinMismatch" or "PanNotAllowed" => "Pan",
        "LegalNameTooLong" => "LegalName",
        _ => "Gstin",
    };
}
