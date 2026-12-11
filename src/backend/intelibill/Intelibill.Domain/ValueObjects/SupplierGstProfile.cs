using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public sealed record SupplierGstProfile
{
    public const string OverseasStateCode = "96";
    public const int LegalNameMaxLength = 180;

    public SupplierRegistrationType RegistrationType { get; }
    public string? Gstin { get; }
    public string? StateCode { get; }
    public string? Pan { get; }
    public string? LegalName { get; }

    internal static SupplierGstProfile SystemSupplier { get; } = new(SupplierRegistrationType.Unregistered, null, null, null, null);

    private SupplierGstProfile(SupplierRegistrationType registrationType, string? gstin, string? stateCode, string? pan, string? legalName)
    {
        RegistrationType = registrationType;
        Gstin = gstin;
        StateCode = stateCode;
        Pan = pan;
        LegalName = legalName;
    }

    public static ErrorOr<SupplierGstProfile> Create(
        SupplierRegistrationType registrationType, string? gstin, string? stateCode, string? pan, string? legalName)
    {
        if (!Enum.IsDefined(registrationType))
        {
            return Errors.SupplierGst.RegistrationTypeInvalid;
        }

        var identifier = Common.Gstin.Normalize(gstin);
        var state = TrimOptional(stateCode);
        var normalizedPan = Common.Pan.Normalize(pan);
        var normalizedName = TrimOptional(legalName);
        if (normalizedName?.Length > LegalNameMaxLength)
        {
            return Errors.SupplierGst.LegalNameTooLong;
        }

        if (registrationType is SupplierRegistrationType.Overseas)
        {
            return CreateOverseas(identifier, state, normalizedPan, normalizedName);
        }

        if (registrationType is SupplierRegistrationType.Unregistered)
        {
            return CreateUnregistered(identifier, state, normalizedPan, normalizedName);
        }

        if (identifier is null)
        {
            return Errors.SupplierGst.GstinRequired;
        }

        if (!Common.Gstin.IsValid(identifier))
        {
            return Errors.SupplierGst.GstinInvalid;
        }

        var gstinState = Common.Gstin.StateCodeOf(identifier);
        if (state is not null && state != gstinState)
        {
            return GstStateCodes.IsKnown(state) ? Errors.SupplierGst.GstinStateMismatch : Errors.SupplierGst.StateCodeInvalid;
        }

        if (normalizedPan is not null && !Common.Pan.IsValid(normalizedPan))
        {
            return Errors.SupplierGst.PanInvalid;
        }

        if (normalizedPan is not null && !Common.Pan.MatchesGstin(normalizedPan, identifier))
        {
            return Errors.SupplierGst.PanGstinMismatch;
        }

        return new SupplierGstProfile(registrationType, identifier, gstinState, normalizedPan, normalizedName);
    }

    private static ErrorOr<SupplierGstProfile> CreateUnregistered(string? gstin, string? state, string? pan, string? legalName)
    {
        if (gstin is not null)
        {
            return Errors.SupplierGst.GstinNotAllowed;
        }

        if (state is null)
        {
            return Errors.SupplierGst.StateRequired;
        }

        if (!GstStateCodes.IsKnown(state))
        {
            return Errors.SupplierGst.StateCodeInvalid;
        }

        if (pan is not null && !Common.Pan.IsValid(pan))
        {
            return Errors.SupplierGst.PanInvalid;
        }

        return new SupplierGstProfile(SupplierRegistrationType.Unregistered, null, state, pan, legalName);
    }

    private static ErrorOr<SupplierGstProfile> CreateOverseas(string? gstin, string? state, string? pan, string? legalName)
    {
        if (gstin is not null)
        {
            return Errors.SupplierGst.GstinNotAllowed;
        }

        if (state is not null && state != OverseasStateCode)
        {
            return Errors.SupplierGst.OverseasStateInvalid;
        }

        if (pan is not null)
        {
            return Errors.SupplierGst.PanNotAllowed;
        }

        return new SupplierGstProfile(SupplierRegistrationType.Overseas, null, OverseasStateCode, null, legalName);
    }

    private static string? TrimOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
