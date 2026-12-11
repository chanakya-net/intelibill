using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public static class CustomerGstRegistration
{
    public static ErrorOr<Success> Validate(CustomerRegistrationType? type, string? gstin, string? stateCode, string? uin = null)
    {
        var normalizedGstin = Gstin.Normalize(gstin);
        var normalizedUin = Gstin.Normalize(uin);
        if (normalizedUin is not null && (type is not CustomerRegistrationType.Uin || normalizedGstin is not null))
        {
            return Errors.CustomerGst.RegistrationTypeInvalid;
        }

        var identifier = normalizedUin ?? normalizedGstin;
        var state = string.IsNullOrWhiteSpace(stateCode) ? null : stateCode.Trim();
        if (type is { } selected && !Enum.IsDefined(selected))
        {
            return Errors.CustomerGst.RegistrationTypeInvalid;
        }

        if (type is CustomerRegistrationType.Unregistered && identifier is not null)
        {
            return Errors.CustomerGst.GstinNotAllowed;
        }

        if (type is not null and not CustomerRegistrationType.Unregistered && identifier is null)
        {
            return Errors.CustomerGst.RegistrationTypeNeedsGstin;
        }

        if (identifier is not null)
        {
            if (type is CustomerRegistrationType.Uin && !Uin.IsValid(identifier))
            {
                return Errors.CustomerGst.UinInvalid;
            }

            if (type is not CustomerRegistrationType.Uin && !Gstin.IsValid(identifier))
            {
                return Errors.CustomerGst.GstinInvalid;
            }
        }

        if (state is not null && !GstStateCodes.IsKnown(state))
        {
            return Errors.CustomerGst.StateCodeInvalid;
        }

        if (identifier is not null && state is not null && state != Gstin.StateCodeOf(identifier))
        {
            return Errors.CustomerGst.GstinStateMismatch;
        }

        return Result.Success;
    }
}
