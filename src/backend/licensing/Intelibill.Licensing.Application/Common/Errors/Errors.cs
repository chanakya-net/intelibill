namespace Intelibill.Licensing.Application.Common.Errors;

/// <summary>
/// The licensing error catalogue: code <c>Group.Name</c> lives at <c>Errors.Group.Name</c>, one group per code prefix.
/// A code with more than one message (kept because the message is on the wire) has one member per message, each named
/// for its case, and an entry in <c>LicensingErrorCatalogueTests</c>.
/// </summary>
public static partial class Errors;
